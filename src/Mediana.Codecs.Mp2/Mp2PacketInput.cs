// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Mp2
{
    internal class Mp2PacketInput(int streamIndex, bool fragmented, MediaBufferAllocator allocator) : IDisposable
    {
        private MediaBuffer? packet;
        private MediaDuration? packetDuration;
        private int offset;
        private WritableMediaBuffer? partial;
        private int partialLength;
        private MediaTimestamp? timestamp;
        private MediaTimestamp? frameTimestamp;

        public bool HasPacket => packet is not null;
        public bool HasIncompleteFrame => partialLength != 0;

        public void Accept(MediaPacket input)
        {
            if (input.StreamIndex != streamIndex || input.Data.IsEmpty)
            {
                throw new InvalidDataException("The Layer II packet is empty or belongs to another stream.");
            }
            timestamp = input.PresentationTime ?? timestamp;
            packetDuration = input.Duration;
            packet = input.RetainData();
            offset = 0;
        }

        public bool TryRead(out ReadOnlySpan<byte> data, out Mp2FrameHeader header, out MediaTimestamp? time,
            out MediaDuration? duration)
        {
            data = [];
            header = default;
            time = null;
            duration = null;
            if (packet is null)
            {
                return false;
            }
            ReadOnlySpan<byte> remaining = packet.Memory.Span[offset..];
            if (!fragmented)
            {
                header = Mp2FrameHeader.Read(remaining);
                if (remaining.Length != header.FrameBytes)
                {
                    throw new InvalidDataException("A Layer II access unit must contain one complete frame.");
                }
                data = remaining;
                time = TakeTimestamp();
                duration = packetDuration;
                offset += data.Length;
                return true;
            }
            if (partialLength == 0)
            {
                frameTimestamp = TakeTimestamp();
                if (remaining.Length >= Mp2FrameHeader.HeaderBytes)
                {
                    header = Mp2FrameHeader.Read(remaining);
                    if (remaining.Length >= header.FrameBytes)
                    {
                        data = remaining[..header.FrameBytes];
                        time = frameTimestamp;
                        offset += data.Length;
                        return true;
                    }
                }
            }
            return ContinueFrame(out data, out header, out time);
        }

        private bool ContinueFrame(out ReadOnlySpan<byte> data, out Mp2FrameHeader header, out MediaTimestamp? time)
        {
            data = [];
            header = default;
            time = null;
            partial ??= allocator.Allocate(Mp2FrameHeader.MaximumIndexedFrameBytes);
            FillPartial(Mp2FrameHeader.HeaderBytes);
            if (partialLength < Mp2FrameHeader.HeaderBytes)
            {
                return false;
            }
            header = Mp2FrameHeader.Read(partial.Span);
            FillPartial(header.FrameBytes);
            if (partialLength < header.FrameBytes)
            {
                return false;
            }
            data = partial.Span[..partialLength];
            time = frameTimestamp;
            partialLength = 0;
            return true;
        }

        private void FillPartial(int requiredLength)
        {
            if (partialLength >= requiredLength)
            {
                return;
            }
            ReadOnlySpan<byte> remaining = packet!.Memory.Span[offset..];
            int copy = Math.Min(requiredLength - partialLength, remaining.Length);
            remaining[..copy].CopyTo(partial!.Span[partialLength..]);
            partialLength += copy;
            offset += copy;
        }

        private MediaTimestamp? TakeTimestamp()
        {
            MediaTimestamp? result = timestamp;
            timestamp = null;
            return result;
        }

        public void ReleaseConsumedPacket()
        {
            if (packet is not null && offset == packet.Memory.Length)
            {
                packet.Dispose();
                packet = null;
            }
        }

        public void Dispose()
        {
            packet?.Dispose();
            partial?.Dispose();
            packet = null;
            partial = null;
            packetDuration = null;
            offset = partialLength = 0;
            timestamp = frameTimestamp = null;
        }
    }
}
