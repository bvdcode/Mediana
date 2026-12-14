// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal class RtpVp8Depacketizer(EncodedStreamInfo stream, MediaBufferAllocator allocator) : IRtpDepacketizer
    {
        private readonly RtpVp8FrameAssembler assembler = new(allocator);
        private MediaPacket? pending;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (pending is not null)
            {
                throw new InvalidOperationException("Read the previous VP8 RTP frame before pushing another.");
            }
            if (assembler.TryAssemble(packet, missingPackets, out ReadOnlySpan<byte> frame, out Vp8FrameTag tag))
            {
                WritableMediaBuffer? fragments = assembler.DetachFragments();
                using WritableMediaBuffer payload = fragments ?? allocator.AllocateForOverwrite(frame.Length);
                if (fragments is null)
                {
                    frame.CopyTo(payload.Span);
                }
                pending = new(stream.StreamIndex, payload, frame.Length, timestamp, isKeyFrame: tag.KeyFrame);
            }
        }

        public MediaPacket? Read()
        {
            MediaPacket? packet = pending;
            pending = null;
            return packet;
        }

        public void CompleteInput() => assembler.Dispose();

        public void Dispose()
        {
            pending?.Dispose();
            pending = null;
            assembler.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
