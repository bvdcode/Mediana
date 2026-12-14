// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vc3
{
    internal readonly struct Vc3BlockReader(Vc3CodingUnitHeader header)
    {
        private static ReadOnlySpan<byte> Scan =>
        [
            0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5,
            12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
            35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51,
            58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
        ];
        private const int RunFlag = 128;
        private const int OffsetFlag = 256;
        private readonly Vc3EntropyTables entropy = Vc3EntropyTables.Get(header.Profile.EntropyTable);
        private readonly int offsetBits = header.Precision == 8 ? 4 : 6;
        private readonly int shift = header.Precision == 12 ? 2 : 0;
        private readonly int scaleShift = header.Profile.Id is 1235 or 1241 or 1250 ? 3 : 5;
        private readonly int maximum = header.Precision == 8 ? 1023 : 4095;
        private readonly int bias = 1 << (header.Precision + 2);
        private readonly bool scaledRounding = header.Version >= 5;

        internal ulong Read(ref MsbBitReader bits, scoped Span<int> coefficients, ref int dc,
            scoped ReadOnlySpan<byte> weights, int scale)
        {
            coefficients.Clear();
            int dcBits = entropy.Dc.Read(ref bits);
            if (dcBits != 0)
            {
                int delta = bits.Read(dcBits);
                dc += delta < (1 << (dcBits - 1)) ? delta + 1 - (1 << dcBits) : delta;
            }
            coefficients[0] = (Math.Clamp(dc, -maximum - 1, maximum) << shift) + bias;
            ulong nonzero = 1;
            int position = 0;
            int divisor = 1 << scaleShift;
            ReadOnlySpan<byte> scan = Scan;
            while (true)
            {
                int symbol = entropy.Amplitude.Read(ref bits);
                if (symbol == 0)
                {
                    return nonzero;
                }
                bool negative = bits.Read(1) != 0;
                int amplitude = symbol & 127;
                if ((symbol & OffsetFlag) != 0)
                {
                    amplitude += bits.Read(offsetBits) * 64;
                }
                position++;
                if ((symbol & RunFlag) != 0)
                {
                    position += entropy.Run.Read(ref bits);
                }
                if (position >= scan.Length)
                {
                    throw new InvalidDataException("A VC-3 zero run exceeds its DCT block.");
                }
                int coefficient = scan[position];
                int weight = weights[coefficient];
                int step = weight * scale;
                int rounding = (scaledRounding ? step : weight) == divisor ? 0 : divisor / 2;
                int magnitude = (amplitude * step + step / 2 + rounding) >> scaleShift;
                int signed = Math.Clamp(negative ? -magnitude : magnitude, -maximum - 1, maximum);
                coefficients[coefficient] = signed << shift;
                nonzero |= 1UL << coefficient;
            }
        }
    }
}
