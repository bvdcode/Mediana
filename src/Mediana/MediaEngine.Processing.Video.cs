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
            TimeBase outputClock = ResolveVideoOutputClock(request, input, stream, selection, token);
            MediaTimeRange? sourcePresentation = (input.Reader as IContainerPresentationReader)?.GetPresentationRange(stream.StreamIndex, token);
            ProcessedMediaTrack? indexedTrack = await TryOpenRequestedIndexedVideoTrackAsync(request, input, stream, selection,
                sourcePresentation, outputClock, token).ConfigureAwait(false);
            if (indexedTrack is not null)
            {
                return indexedTrack;
            }
            return await CreateVideoEncodingTrackAsync(request, input, stream, selection, sourcePresentation, outputClock, token)
                .ConfigureAwait(false);
        }

        private static TimeBase ResolveVideoOutputClock(VideoEncodingRequest request, MediaTrackInput input,
            EncodedStreamInfo stream, MediaTimeRange? selection, CancellationToken token)
        {
            if (request.OutputTimeBase is TimeBase declared)
            {
                return declared;
            }
            if (input.Reader is not IIndexedPacketTimingReader clocks)
            {
                throw new NotSupportedException("Automatic video clock selection requires indexed presentation clocks.");
            }
            TimeBase outputClock = VideoSegmentPlanner.GetTimeBase(clocks, stream.StreamIndex, token);
            if (selection is MediaTimeRange selected)
            {
                outputClock = TimeBase.Common(outputClock, selected.End.ReduceClock().TimeBase);
            }
            return outputClock;
        }

        private async ValueTask<ProcessedMediaTrack?> TryOpenRequestedIndexedVideoTrackAsync(VideoEncodingRequest request,
            MediaTrackInput input, EncodedStreamInfo stream, MediaTimeRange? selection, MediaTimeRange? sourcePresentation,
            TimeBase outputClock, CancellationToken token)
        {
            if (request.IndexedGroups is not IndexedVideoEncodingOptions indexed ||
                selection is not MediaTimeRange interval || sourcePresentation is not MediaTimeRange declaredRange)
            {
                return null;
            }
            return await TryOpenIndexedVideoTrackAsync(request, input, stream, indexed, interval, declaredRange, outputClock, token)
                .ConfigureAwait(false);
        }

        private async ValueTask<ProcessedMediaTrack> CreateVideoEncodingTrackAsync(VideoEncodingRequest request,
            MediaTrackInput input, EncodedStreamInfo stream, MediaTimeRange? selection, MediaTimeRange? sourcePresentation,
            TimeBase outputClock, CancellationToken token)
        {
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
