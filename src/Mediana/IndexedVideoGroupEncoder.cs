// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Threading.Channels;
using Mediana.Codecs;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.Processing;

namespace Mediana
{
    internal class IndexedVideoGroupEncoder(IDecoderFactory<VideoFrame> decoderFactory, EncodedStreamInfo stream,
        MediaTrackInput input, VideoEncodingRequest request, VideoDisplayMatrix matrix, VideoFormat outputFormat, TimeBase clock)
    {
        public async Task WriteAsync(IndexedVideoDecodeGroup group, ChannelWriter<MediaPacket> writer, CancellationToken token)
        {
            using MediaDecodePipeline<VideoFrame> decoder = new(group,
                decoderFactory.Create(stream, input.InputAllocator), stream.StreamIndex);
            await using VideoPresentationReader presentation = new(ReadDecodedAsync, group.Interval, request.IntervalAlignment);
            VideoFrame? opening = await presentation.ReadFrameAsync(token).ConfigureAwait(false)
                ?? throw new InvalidDataException("The indexed group contains no pictures.");
            try
            {
                using VideoPreparationSequence preparation = new(opening.Format, matrix, input.Allocator, request.Preparation);
                using IIndependentVideoEncoder encoder = (IIndependentVideoEncoder)request.Encoder.Create(outputFormat, clock,
                    input.Allocator, request.OutputStreamIndex);
                encoder.StartGroup(group.EncoderGroupIndex);
                await using MediaEncodeSource<VideoFrame> source = new(ReadPreparedAsync, encoder);
                long count = 0;
                while (await source.ReadPacketAsync(token).ConfigureAwait(false) is MediaPacket packet)
                {
                    bool written = false;
                    try
                    {
                        await writer.WriteAsync(packet, token).ConfigureAwait(false);
                        written = true;
                        count++;
                    }
                    finally
                    {
                        if (!written)
                        {
                            packet.Dispose();
                        }
                    }
                }
                if (count != group.FrameCount)
                {
                    throw new InvalidDataException("The encoded group frame count differs from its index.");
                }

                async ValueTask<VideoFrame?> ReadPreparedAsync(CancellationToken cancellationToken)
                {
                    using VideoFrame? frame = opening ?? await presentation.ReadFrameAsync(cancellationToken).ConfigureAwait(false);
                    opening = null;
                    return frame is null ? null : preparation.Apply(frame, cancellationToken);
                }
            }
            finally
            {
                opening?.Dispose();
            }

            async ValueTask<VideoFrame?> ReadDecodedAsync(CancellationToken cancellationToken)
            {
                input.Budget.CountFrameRead();
                return await decoder.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
