// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Rtp
{
    internal class RtpAudioDepacketizer(EncodedStreamInfo stream, RtpPacketDuration duration, MediaBufferAllocator allocator,
        bool independent = false, Action<ReadOnlySpan<byte>, Span<byte>>? copyPayload = null)
        : IRtpDepacketizer
    {
        private MediaPacket? pending;
        private bool started;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (pending is not null)
            {
                throw new InvalidOperationException("Read the previous RTP audio packet before pushing another.");
            }
            if (packet.Payload.IsEmpty)
            {
                return;
            }

            int samples = duration(packet.Payload.Span);
            using WritableMediaBuffer writable = allocator.AllocateForOverwrite(packet.Payload.Length);
            if (copyPayload is null)
            {
                packet.Payload.Span.CopyTo(writable.Span);
            }
            else
            {
                copyPayload(packet.Payload.Span, writable.Span);
            }
            pending = new(stream.StreamIndex, writable, packet.Payload.Length, timestamp, independent || !started,
                decodeTime: timestamp, duration: new MediaDuration(samples, stream.TimeBase));
            started = true;
        }

        public MediaPacket? Read()
        {
            MediaPacket? packet = pending;
            pending = null;
            return packet;
        }

        public void Dispose()
        {
            pending?.Dispose();
            pending = null;
            GC.SuppressFinalize(this);
        }
    }
}
