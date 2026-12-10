// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    internal readonly record struct HevcNalHeader(int Type, int Layer, int TemporalId)
    {
        public const int Length = 2;
        public bool IsBaseLayer => Layer == 0;
        public bool IsVcl => Type < 32;
        public bool StartsAccessUnit => Type is 32 or 33 or 34 or 35 or 39 or (>= 41 and <= 44) or (>= 48 and <= 55);

        public static HevcNalHeader Read(ReadOnlySpan<byte> data)
        {
            if (!TryRead(data, out HevcNalHeader header))
            {
                throw new InvalidDataException("Invalid HEVC NAL header.");
            }
            return header;
        }

        public static bool TryRead(ReadOnlySpan<byte> data, out HevcNalHeader header)
        {
            header = default;
            if (data.Length < Length || (data[0] & 128) != 0 || (data[1] & 7) == 0)
            {
                return false;
            }

            header = new((data[0] >> 1) & 63, ((data[0] & 1) << 5) | (data[1] >> 3), (data[1] & 7) - 1);
            return true;
        }
    }
}
