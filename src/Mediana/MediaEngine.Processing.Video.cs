// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.Processing;

namespace Mediana
{
    public partial class MediaEngine
    {
        internal async ValueTask<ProcessedMediaTrack> OpenVideoTrackAsync(VideoEncodingRequest request, MediaTrackInput input, CancellationToken token)
        {
            EncodedStreamInfo stream = input.Select(request.InputStreamIndex, MediaKind.Video);
            MediaTimeRange? selection = input.GetSelection(stream.StreamIndex, token);
            TimeBase outputClock;
            if (request.OutputTimeBase is TimeBase declared) { outputClock = declared; }
            else
            {
                if (input.Reader is not IIndexedPacketTimingReader clocks)
                { throw new NotSupportedException("Automatic video clock selection requires indexed presentation clocks."); }
                outputClock = VideoSegmentPlanner.GetTimeBase(clocks, stream.StreamIndex, token);
                if (selection is MediaTimeRange selected)
                { outputClock = TimeBase.Common(outputClock, selected.End.ReduceClock().TimeBase); }
            }
            MediaTimeRange? sourcePresentation = (input.Reader as IContainerPresentationReader)?.GetPresentationRange(stream.StreamIndex, token);
            if (request.IndexedGroups is IndexedVideoEncodingOptions indexed &&
                selection is MediaTimeRange interval && sourcePresentation is MediaTimeRange declaredRange)
            {
                ProcessedMediaTrack? indexedTrack = await TryOpenIndexedVideoTrackAsync(request, input, stream, indexed,
                    interval, declaredRange, outputClock, token).ConfigureAwait(false);
                if (indexedTrack is not null)
                {
                    return indexedTrack;
                }
            }
            MediaDecodePipeline<VideoFrame> pipeline = CreateProcessingDecoder(stream, decoders, input);
            if (input.Selection is MediaTimeRange requested) { await pipeline.SeekAsync(requested.Start, token).ConfigureAwait(false); }
            if (request.DiscardUnusedPreroll && input.Reader is IIndexedPresentationTimingReader &&
                selection is MediaTimeRange presentationRange)
            {
                pipeline.SetVideoPresentationStart(presentationRange.Start);
            }
            VideoPresentationReader presentation = input.Resources.OwnAsync(new VideoPresentationReader(ReadDecodedAsync, selection,
                request.IntervalAlignment, sourcePresentation));
            using VideoFrame first = await presentation.ReadFrameAsync(token).ConfigureAwait(false)
                ?? throw new InvalidDataException("The selected video interval contains no frames.");
            VideoDisplayMatrix matrix = stream.DisplayMatrix ?? throw new NotSupportedException("Video encoding requires a declared display transform.");
            VideoPreparationSequence preparation = input.Resources.Own(new VideoPreparationSequence(first.Format, matrix, input.Allocator, request.Preparation));
            IMediaEncoder<VideoFrame> encoder = input.Resources.Own(request.Encoder.Create(preparation.OutputFormat, outputClock, input.Allocator, request.OutputStreamIndex));
            VideoFrame? opening = input.Resources.Own(first.Retain());
            MediaInputProgress progress = new();
            bool changesGeometry = first.Format.Width != preparation.OutputFormat.Width ||
                first.Format.Height != preparation.OutputFormat.Height;
            IEncodedPacketSource source;
            if (request.BufferPreparedFrames && !changesGeometry && request.IndependentGroupFrameCapacity is int frameCapacity)
            {
                if (encoder is not IIndependentVideoEncoder groupEncoder || groupEncoder.GroupInterval == TimeSpan.Zero)
                {
                    throw new NotSupportedException("The video encoder configuration does not support independent groups.");
                }
                ArgumentOutOfRangeException.ThrowIfLessThan(frameCapacity, groupEncoder.MinimumBufferedFrames);
                source = new IndependentVideoEncodeSource(ReadPreparedAsync,
                    () => (IIndependentVideoEncoder)request.Encoder.Create(preparation.OutputFormat, outputClock, input.Allocator, request.OutputStreamIndex),
                    groupEncoder, frameCapacity);
            }
            else
            {
                source = (request.BufferPreparedFrames, changesGeometry) switch
                {
                    (true, true) => new BufferedMediaEncodeSource<VideoFrame>(ReadNextVideoAsync, encoder, PrepareVideo),
                    (true, false) => new BufferedMediaEncodeSource<VideoFrame>(ReadPreparedAsync, encoder),
                    (false, _) => new MediaEncodeSource<VideoFrame>(ReadPreparedAsync, encoder, request.OverlapPreparation)
                };
            }
            return new(source, () => new(stream.StreamIndex, encoder.Stream, progress.GetSnapshot().Frames, 0, 0, 0, null, null), progress);

            async ValueTask<VideoFrame?> ReadDecodedAsync(CancellationToken cancellationToken)
            {
                input.Budget.CountFrameRead();
                return await pipeline.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            async ValueTask<VideoFrame?> ReadPreparedAsync(CancellationToken cancellationToken)
            {
                using VideoFrame? frame = await ReadNextVideoAsync(cancellationToken).ConfigureAwait(false);
                return frame is null ? null : PrepareVideo(frame, cancellationToken);
            }

            ValueTask<VideoFrame?> ReadNextVideoAsync(CancellationToken cancellationToken)
            {
                if (opening is null)
                {
                    return presentation.ReadFrameAsync(cancellationToken);
                }
                VideoFrame frame = opening;
                opening = null;
                return ValueTask.FromResult<VideoFrame?>(frame);
            }

            VideoFrame PrepareVideo(VideoFrame frame, CancellationToken cancellationToken)
            {
                progress.Add(frame.Duration);
                return preparation.Apply(frame, cancellationToken);
            }
        }
    }
}
