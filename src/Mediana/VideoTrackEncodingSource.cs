// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.Processing;

namespace Mediana
{
    internal class VideoTrackEncodingSource
    {
        private readonly VideoPresentationReader presentation;
        private readonly VideoPreparationSequence preparation;
        private readonly IMediaEncoder<VideoFrame> encoder;
        private readonly VideoEncodingRequest request;
        private readonly MediaBufferAllocator allocator;
        private readonly TimeBase outputClock;
        private readonly MediaInputProgress progress;
        private readonly VideoFrame? initialFrame;
        private VideoFrame? opening;

        internal VideoTrackEncodingSource(VideoPresentationReader presentation, VideoPreparationSequence preparation,
            IMediaEncoder<VideoFrame> encoder, VideoEncodingRequest request, MediaBufferAllocator allocator,
            TimeBase outputClock, VideoFrame initialFrame, MediaInputProgress progress)
        {
            this.presentation = presentation;
            this.preparation = preparation;
            this.encoder = encoder;
            this.request = request;
            this.allocator = allocator;
            this.outputClock = outputClock;
            this.progress = progress;
            this.initialFrame = initialFrame;
            opening = initialFrame;
        }

        internal IEncodedPacketSource Create()
        {
            bool changesGeometry = initialFrame!.Format.Width != preparation.OutputFormat.Width ||
                initialFrame.Format.Height != preparation.OutputFormat.Height;
            if (request.BufferPreparedFrames && !changesGeometry && request.IndependentGroupFrameCapacity is int frameCapacity)
            {
                return CreateIndependent(frameCapacity);
            }
            return (request.BufferPreparedFrames, changesGeometry) switch
            {
                (true, true) => new BufferedMediaEncodeSource<VideoFrame>(ReadNextVideoAsync, encoder, PrepareVideo),
                (true, false) => new BufferedMediaEncodeSource<VideoFrame>(ReadPreparedAsync, encoder),
                (false, _) => new MediaEncodeSource<VideoFrame>(ReadPreparedAsync, encoder, request.OverlapPreparation)
            };
        }

        private IEncodedPacketSource CreateIndependent(int frameCapacity)
        {
            if (encoder is not IIndependentVideoEncoder groupEncoder || groupEncoder.GroupInterval == TimeSpan.Zero)
            {
                throw new NotSupportedException("The video encoder configuration does not support independent groups.");
            }
            ArgumentOutOfRangeException.ThrowIfLessThan(frameCapacity, groupEncoder.MinimumBufferedFrames);
            return new IndependentVideoEncodeSource(ReadPreparedAsync,
                () => (IIndependentVideoEncoder)request.Encoder.Create(preparation.OutputFormat, outputClock, allocator,
                    request.OutputStreamIndex), groupEncoder, frameCapacity);
        }

        private async ValueTask<VideoFrame?> ReadPreparedAsync(CancellationToken cancellationToken)
        {
            using VideoFrame? frame = await ReadNextVideoAsync(cancellationToken).ConfigureAwait(false);
            return frame is null ? null : PrepareVideo(frame, cancellationToken);
        }

        private ValueTask<VideoFrame?> ReadNextVideoAsync(CancellationToken cancellationToken)
        {
            if (opening is null)
            {
                return presentation.ReadFrameAsync(cancellationToken);
            }
            VideoFrame frame = opening;
            opening = null;
            return ValueTask.FromResult<VideoFrame?>(frame);
        }

        private VideoFrame PrepareVideo(VideoFrame frame, CancellationToken cancellationToken)
        {
            progress.Add(frame.Duration);
            return preparation.Apply(frame, cancellationToken);
        }
    }
}
