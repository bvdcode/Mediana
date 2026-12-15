// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Rtp
{
    internal class RtpAv1Depacketizer(EncodedStreamInfo stream, MediaBufferAllocator allocator) : IRtpDepacketizer
    {
        private readonly RtpAv1TemporalUnit unit = new(allocator);
        private MediaTimestamp? current;
        private MediaPacket? pending;
        private MediaPacket? following;
        private bool needsKeyFrame = true;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (pending is not null)
            {
                throw new InvalidOperationException("Drain the previous AV1 temporal units before pushing another packet.");
            }
            if (missingPackets != 0)
            {
                Discard();
            }
            if (packet.Payload.IsEmpty)
            {
                return;
            }

            bool accepted = false;
            try
            {
                RtpAv1PayloadReader reader = new(packet.Payload.Span, packet.Marker);
                if (current is not null && current != timestamp)
                {
                    Finish();
                }
                if (reader.NewSequence && current is not null)
                {
                    Discard();
                }
                if (reader.Continuation != unit.InFragment)
                {
                    Discard();
                    if (reader.Continuation)
                    {
                        return;
                    }
                }
                current = timestamp;
                unit.Append(ref reader);
                if (packet.Marker)
                {
                    Finish();
                }
                accepted = true;
            }
            finally
            {
                if (!accepted)
                {
                    Discard();
                }
            }
        }

        public MediaPacket? Read()
        {
            MediaPacket? result = pending;
            pending = following;
            following = null;
            return result;
        }

        public void CompleteInput()
        {
            Finish();
            unit.Dispose();
        }

        private void Finish()
        {
            if (current is not MediaTimestamp time)
            {
                return;
            }
            current = null;
            needsKeyFrame |= unit.InFragment;
            MediaPacket? packet = unit.Finish(stream.StreamIndex, time, needsKeyFrame);
            if (packet is not null)
            {
                needsKeyFrame = false;
                // A timestamp change without a marker may complete two units on the same push.
                if (pending is null)
                {
                    pending = packet;
                }
                else
                {
                    following = packet;
                }
            }
        }

        private void Discard()
        {
            unit.Clear();
            current = null;
            needsKeyFrame = true;
        }

        public void Dispose()
        {
            pending?.Dispose();
            pending = null;
            following?.Dispose();
            following = null;
            unit.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
