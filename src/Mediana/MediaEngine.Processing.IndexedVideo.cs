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
        private async ValueTask<ProcessedMediaTrack?> TryOpenIndexedVideoTrackAsync(VideoEncodingRequest request,
            MediaTrackInput input, EncodedStreamInfo stream, IndexedVideoEncodingOptions options,
            MediaTimeRange interval, MediaTimeRange declared, TimeBase outputClock, CancellationToken token)
        {
            if (request.IntervalAlignment != VideoIntervalAlignment.CompleteFrames ||
                (request.Preparation.ColorResolver is { } resolver && resolver != VideoColorPolicy.ResolveForEncoding) ||
                request.Preparation.WarningHandler is not null ||
                stream.Format.Boundary != EncodedPacketBoundary.AccessUnit ||
                stream.DisplayMatrix is not VideoDisplayMatrix matrix)
            {
                return null;
            }
            IDecoderFactory<VideoFrame> decoderFactory = SelectDecoder(stream, decoders);
            if (decoderFactory is not IIndependentVideoDecoderFactory independent ||
                independent.CreateIndependentGroupInspector(stream) is not IRandomAccessInspector inspector)
            {
                return null;
            }
            IMediaEncoder<VideoFrame> encoder = request.Encoder.Create(options.OutputFormat, outputClock, input.Allocator, request.OutputStreamIndex);
            bool encoderOwned = false;
            try
            {
                if (encoder is not IIndependentVideoEncoder declaration || declaration.GroupInterval == TimeSpan.Zero)
                {
                    return null;
                }
                int maximumGroups = Math.Min(options.MaximumGroups, Environment.ProcessorCount + 1);
                if (request.IndependentGroupFrameCapacity is int capacity)
                {
                    maximumGroups = Math.Min(maximumGroups, capacity / declaration.MinimumBufferedFrames);
                }
                if (maximumGroups < 2)
                {
                    return null;
                }
                IndexedVideoDecodeGroup[]? groups = await IndexedVideoGroupPlanner.TryOpenAsync(input, stream.StreamIndex, inspector,
                    interval, declared, declaration.GroupInterval, maximumGroups, token).ConfigureAwait(false);
                if (groups is null)
                {
                    return null;
                }
                input.Resources.Own(encoder);
                encoderOwned = true;
                foreach (IndexedVideoDecodeGroup group in groups)
                {
                    input.Resources.Own(group);
                }
                MediaInputProgress progress = new();
                IndexedVideoGroupEncoder worker = new(decoderFactory, stream, input, request, matrix, options.OutputFormat, outputClock);
                IndexedVideoEncodeSource source = new(groups, declaration, worker, progress);
                return new(source, () => new(stream.StreamIndex, encoder.Stream, progress.GetSnapshot().Frames,
                    0, 0, 0, null, null), progress);
            }
            finally
            {
                if (!encoderOwned)
                {
                    encoder.Dispose();
                }
            }
        }
    }
}
