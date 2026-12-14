// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal class RtpVp9Depacketizer(EncodedStreamInfo stream, MediaBufferAllocator allocator) : IRtpDepacketizer
    {
        private readonly RtpPayloadAssembly fragments = new(allocator);
        private MediaPacket? pending;
        private uint frameTime;
        private RtpVp9PayloadDescriptor first;
        private bool needsKeyFrame = true;
        private bool keyFrame;
        private int sizeHint;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (pending is not null)
            {
                throw new InvalidOperationException("Read the previous VP9 RTP frame before pushing another.");
            }
            if (missingPackets != 0)
            {
                DiscardFrame();
            }
            if (packet.Payload.IsEmpty)
            {
                return;
            }
            if (!RtpVp9PayloadDescriptor.TryParse(packet.Payload.Span, out RtpVp9PayloadDescriptor header))
            {
                DiscardFrame();
                throw new InvalidDataException("Invalid VP9 RTP payload descriptor or empty fragment.");
            }

            // E ends a layer. The RTP marker ends the entire picture, possibly several layers later.
            if (header.SpatialLayer != 0)
            {
                if (fragments.Length != 0)
                {
                    DiscardFrame();
                }
                return;
            }
            if ((packet.Marker && !header.EndsFrame) ||
                (!packet.Marker && header.EndsFrame && header.LayerIndices is null))
            {
                DiscardFrame();
                return;
            }

            ReadOnlySpan<byte> data = packet.Payload.Span[header.Length..];
            if (header.StartsFrame)
            {
                if (fragments.Length != 0)
                {
                    DiscardFrame();
                }
                Vp9FramePrefix.Read(data, out keyFrame);
                if (needsKeyFrame && !keyFrame)
                {
                    return;
                }
                frameTime = packet.Timestamp;
                first = header;
            }
            else if (fragments.Length == 0 || frameTime != packet.Timestamp ||
                first.PictureId != header.PictureId || first.Flexible != header.Flexible ||
                first.LayerIndices != header.LayerIndices || first.TemporalBaseIndex != header.TemporalBaseIndex ||
                first.Predicted != header.Predicted)
            {
                DiscardFrame();
                return;
            }

            if (!header.EndsFrame)
            {
                data.CopyTo(fragments.Reserve(data.Length, sizeHint));
                return;
            }
            int length = checked(fragments.Length + data.Length);
            using WritableMediaBuffer buffer = Finish(data);
            pending = new(stream.StreamIndex, buffer, length, timestamp, isKeyFrame: keyFrame);
            needsKeyFrame = false;
            sizeHint = length;
        }

        private WritableMediaBuffer Finish(ReadOnlySpan<byte> tail)
        {
            if (fragments.Length == 0)
            {
                WritableMediaBuffer buffer = allocator.AllocateForOverwrite(tail.Length);
                tail.CopyTo(buffer.Span);
                return buffer;
            }
            fragments.Append(tail);
            return fragments.Detach();
        }

        private void DiscardFrame()
        {
            fragments.Clear();
            needsKeyFrame = true;
        }

        public MediaPacket? Read()
        {
            MediaPacket? packet = pending;
            pending = null;
            return packet;
        }

        public void CompleteInput() => fragments.Dispose();

        public void Dispose()
        {
            pending?.Dispose();
            pending = null;
            fragments.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
