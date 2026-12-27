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
            VideoPresentationReader presentation = await OpenVideoPresentationAsync(request, input, stream, selection,
                sourcePresentation, token).ConfigureAwait(false);
            using VideoFrame first = await presentation.ReadFrameAsync(token).ConfigureAwait(false)
                ?? throw new InvalidDataException("The selected video interval contains no frames.");
            VideoDisplayMatrix matrix = stream.DisplayMatrix ?? throw new NotSupportedException("Video encoding requires a declared display transform.");
            VideoPreparationSequence preparation = input.Resources.Own(new VideoPreparationSequence(first.Format, matrix, input.Allocator, request.Preparation));
            IMediaEncoder<VideoFrame> encoder = input.Resources.Own(request.Encoder.Create(preparation.OutputFormat, outputClock, input.Allocator, request.OutputStreamIndex));
            VideoFrame? opening = input.Resources.Own(first.Retain());
            MediaInputProgress progress = new();
            VideoTrackEncodingSource sourceFactory = new(presentation, preparation, encoder, request, input.Allocator,
                outputClock, opening, progress);
            IEncodedPacketSource source = sourceFactory.Create();
            return new(source, () => new(stream.StreamIndex, encoder.Stream, progress.GetSnapshot().Frames, 0, 0, 0, null, null), progress);
        }
    }
}
