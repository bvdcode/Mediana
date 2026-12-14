// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Rtp
{
    internal class RtpAudioDepacketizer(EncodedStreamInfo stream, RtpPacketDuration duration, MediaBufferAllocator allocator,
        bool independent = false)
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
            using WritableMediaBuffer writable = allocator.Allocate(packet.Payload.Length);
            packet.Payload.Span.CopyTo(writable.Span);
            using MediaBuffer payload = writable.Publish();
            pending = new(stream.StreamIndex, payload, timestamp, timestamp, new MediaDuration(samples, stream.TimeBase),
                isKeyFrame: independent || !started);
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
