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
        private readonly RtpPayloadAssembly assembly = new(allocator);
        private MediaPacket? pending;
        private MediaTimestamp? frameTime;
        private ushort? pictureId;
        private byte partition;
        private bool needsKeyFrame = true;
        private bool nonReference;
        private int lastFrameLength;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (pending is not null)
            {
                throw new InvalidOperationException("Read the previous VP8 RTP frame before pushing another.");
            }
            if (packet.Payload.IsEmpty)
            {
                if (missingPackets != 0)
                {
                    DiscardFrame();
                }
                return;
            }
            if (!RtpVp8PayloadDescriptor.TryParse(packet.Payload.Span, out RtpVp8PayloadDescriptor header))
            {
                DiscardFrame();
                throw new InvalidDataException("Invalid VP8 RTP payload descriptor or empty fragment.");
            }

            ReadOnlySpan<byte> data = packet.Payload.Span[header.Length..];
            if (header.StartsFrame)
            {
                if (missingPackets != 0 || frameTime.HasValue)
                {
                    DiscardFrame();
                }
                if (data.Length < Vp8FrameTag.HeaderBytes)
                {
                    DiscardFrame();
                    throw new InvalidDataException("Truncated VP8 RTP frame tag.");
                }
                if (needsKeyFrame && (data[0] & 1) != 0)
                {
                    return;
                }
                if (packet.Marker)
                {
                    using WritableMediaBuffer single = allocator.Allocate(data.Length);
                    data.CopyTo(single.Span);
                    using MediaBuffer payload = single.Publish();
                    Publish(payload, timestamp);
                    return;
                }
                frameTime = timestamp;
                pictureId = header.PictureId;
                nonReference = header.NonReference;
            }
            else
            {
                if (frameTime != timestamp || (pictureId.HasValue && header.PictureId.HasValue && pictureId != header.PictureId)
                    || header.PartitionIndex < partition || (header.PartitionIndex == partition && header.StartOfPartition))
                {
                    DiscardFrame();
                    return;
                }
                if (missingPackets != 0 || assembly.Length == 0)
                {
                    // Consume the rest of a lost non-reference frame without invalidating earlier references.
                    if (nonReference && header.NonReference)
                    {
                        assembly.Clear();
                        if (packet.Marker)
                        {
                            frameTime = null;
                        }
                    }
                    else
                    {
                        DiscardFrame();
                    }
                    return;
                }
                pictureId ??= header.PictureId;
                nonReference &= header.NonReference;
            }
            partition = header.PartitionIndex;
            data.CopyTo(assembly.Reserve(data.Length, lastFrameLength));
            if (packet.Marker)
            {
                frameTime = null;
                using MediaBuffer buffer = assembly.Publish();
                Publish(buffer, timestamp);
            }
        }

        private void Publish(MediaBuffer buffer, MediaTimestamp timestamp)
        {
            needsKeyFrame = true;
            Vp8FrameTag tag = Vp8FrameTag.Read(buffer.Memory.Span, buffer.Memory.Length);
            pending = new(stream.StreamIndex, buffer, timestamp, isKeyFrame: tag.KeyFrame);
            lastFrameLength = buffer.Memory.Length;
            needsKeyFrame = false;
        }

        private void DiscardFrame()
        {
            frameTime = null;
            assembly.Clear();
            needsKeyFrame = true;
        }

        public MediaPacket? Read()
        {
            MediaPacket? packet = pending;
            pending = null;
            return packet;
        }

        public void CompleteInput() => assembly.Dispose();

        public void Dispose()
        {
            pending?.Dispose();
            pending = null;
            assembly.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
