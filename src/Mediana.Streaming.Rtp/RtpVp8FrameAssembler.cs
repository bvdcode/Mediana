// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Reassembles one ordered VP8 RTP stream for synchronous consumers.</summary>
    public class RtpVp8FrameAssembler(MediaBufferAllocator allocator) : IDisposable
    {
        private readonly RtpPayloadAssembly assembly = new(allocator ?? throw new ArgumentNullException(nameof(allocator)));
        private uint? frameTime;
        private ushort? pictureId;
        private byte partition;
        private bool needsKeyFrame = true;
        private bool nonReference;
        private int lastFrameLength;
        private bool disposed;

        /// <summary>
        /// Feed packets from one source in sequence order, with the number of missing packets since the previous call.
        /// A complete frame borrows the input packet or scratch storage. Consume it before returning the input buffer,
        /// calling this method again or disposing the assembler.
        /// </summary>
        public bool TryAssemble(RtpPacket packet, int missingPackets, out ReadOnlySpan<byte> frame, out Vp8FrameTag tag)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(missingPackets);
            frame = default;
            tag = default;
            if (!frameTime.HasValue)
            {
                assembly.Clear();
            }
            if (packet.Payload.IsEmpty)
            {
                if (missingPackets != 0)
                {
                    DiscardFrame();
                }
                return false;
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
                    return false;
                }
                if (packet.Marker)
                {
                    frame = data;
                    tag = ValidateFrame(data);
                    return true;
                }
                frameTime = packet.Timestamp;
                pictureId = header.PictureId;
                nonReference = header.NonReference;
            }
            else
            {
                if (frameTime != packet.Timestamp || (pictureId.HasValue && header.PictureId.HasValue && pictureId != header.PictureId)
                    || header.PartitionIndex < partition || (header.PartitionIndex == partition && header.StartOfPartition))
                {
                    DiscardFrame();
                    return false;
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
                    return false;
                }
                pictureId ??= header.PictureId;
                nonReference &= header.NonReference;
            }
            partition = header.PartitionIndex;
            data.CopyTo(assembly.Reserve(data.Length, lastFrameLength));
            if (!packet.Marker)
            {
                return false;
            }
            frameTime = null;
            frame = assembly.Data;
            tag = ValidateFrame(frame);
            return true;
        }

        internal MediaBuffer TakePayload(ReadOnlySpan<byte> frame)
        {
            if (assembly.Length != 0)
            {
                return assembly.Publish();
            }
            using WritableMediaBuffer single = allocator.AllocateForOverwrite(frame.Length);
            frame.CopyTo(single.Span);
            return single.Publish();
        }

        private Vp8FrameTag ValidateFrame(ReadOnlySpan<byte> frame)
        {
            needsKeyFrame = true;
            Vp8FrameTag tag = Vp8FrameTag.Read(frame, frame.Length);
            lastFrameLength = frame.Length;
            needsKeyFrame = false;
            return tag;
        }

        private void DiscardFrame()
        {
            frameTime = null;
            assembly.Clear();
            needsKeyFrame = true;
        }

        public void Dispose()
        {
            disposed = true;
            assembly.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
