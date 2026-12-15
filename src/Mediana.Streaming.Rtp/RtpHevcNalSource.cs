// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal struct RtpHevcNalSource(ReadOnlyMemory<byte> data, int lengthSize) : IRtpNalSource<RtpHevcNalSource>
    {
        private HevcNalUnitReader reader = new(data, lengthSize);
        private HevcNalHeader header;
        public static int HeaderBytes => HevcNalHeader.Length;
        public readonly bool IsComplete => reader.IsComplete;

        public bool TryRead(out ReadOnlyMemory<byte> unit)
        {
            if (!reader.TryRead(out header, out unit))
            {
                return false;
            }
            if (header.Type >= 48 || (unit.Length == HevcNalHeader.Length && header.Type is not (36 or 37)))
            {
                throw new InvalidDataException("The HEVC NAL unit cannot be carried as a single RTP payload or fragment.");
            }
            return true;
        }

        public readonly void WriteFragmentHeader(Span<byte> destination, byte flags)
        {
            WriteHeader(destination, 49);
            destination[2] = (byte)(header.Type | flags);
        }

        public void IncludeInAggregation(in RtpHevcNalSource next)
        {
            header = new(48, Math.Min(header.Layer, next.header.Layer), Math.Min(header.TemporalId, next.header.TemporalId));
        }

        public readonly void WriteAggregationHeader(Span<byte> destination) => WriteHeader(destination, 48);

        private readonly void WriteHeader(Span<byte> destination, int type)
        {
            destination[0] = (byte)((type << 1) | (header.Layer >> 5));
            destination[1] = (byte)(((header.Layer & 31) << 3) | (header.TemporalId + 1));
        }
    }
}
