// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal struct RtpH264NalSource(ReadOnlyMemory<byte> data, int lengthSize) : IRtpNalSource<RtpH264NalSource>
    {
        private H264NalReader reader = new(data, lengthSize, int.MaxValue);
        private byte header;
        public static int HeaderBytes => 1;
        public readonly bool IsComplete => reader.IsComplete;

        public bool TryRead(out ReadOnlyMemory<byte> unit)
        {
            if (!reader.TryRead(out unit))
            {
                return false;
            }
            if (H264Nal.Type(unit.Span) > 23)
            {
                throw new InvalidDataException("An H.264 RTP payload cannot contain a packetization header as a NAL unit.");
            }
            header = unit.Span[0];
            return true;
        }

        public readonly void WriteFragmentHeader(Span<byte> destination, byte flags)
        {
            destination[0] = (byte)((header & 0x60) | 28);
            destination[1] = (byte)((header & 31) | flags);
        }

        public void IncludeInAggregation(in RtpH264NalSource next) =>
            header = (byte)Math.Max(header & 0x60, next.header & 0x60);

        public readonly void WriteAggregationHeader(Span<byte> destination) => destination[0] = (byte)(header | 24);
    }
}
