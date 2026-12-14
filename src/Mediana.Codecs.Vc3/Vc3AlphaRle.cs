// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Vc3
{
    internal static class Vc3AlphaRle
    {
        private static readonly byte[] Scan = CreateScan();

        internal static void Read(ref MsbBitReader bits, scoped Span<ushort> samples, int precision)
        {
            int mode = bits.Read(4);
            switch (mode)
            {
                case 0:
                    foreach (byte position in Scan)
                    {
                        samples[position] = (ushort)bits.Read(precision);
                    }
                    break;
                case 1:
                    ReadRuns(ref bits, samples, precision);
                    break;
                default:
                    throw new InvalidDataException("The VC-3 alpha macroblock mode is reserved.");
            }
        }

        private static void ReadRuns(ref MsbBitReader bits, scoped Span<ushort> samples, int precision)
        {
            int mask = (1 << precision) - 1;
            int recent = mask >> 1;
            int previous = recent;
            int count = 0;
            long start = bits.RemainingBits;
            while (count < Scan.Length)
            {
                bool secondOrder = bits.Read(1) != 0;
                int prefix = ReadUnary(ref bits, 0, 8);
                int run = (1 << prefix) + bits.Read(prefix);
                if (run > Scan.Length - count)
                {
                    throw new InvalidDataException("A VC-3 alpha run exceeds its macroblock.");
                }
                int code;
                if (bits.Read(1) != 0)
                {
                    int riceOrder = precision / 2 - 2;
                    code = (ReadUnary(ref bits, 1, precision - riceOrder - 2) << riceOrder) | bits.Read(riceOrder);
                }
                else
                {
                    code = bits.Read(precision);
                }
                int delta = (code >> 1) ^ -(code & 1);
                int end = count + run;
                while (count < end)
                {
                    int predictor = secondOrder ? 2 * recent - previous : recent;
                    previous = recent;
                    recent = (predictor + delta) & mask;
                    samples[Scan[count++]] = (ushort)recent;
                }
            }
            if (start - bits.RemainingBits > precision * Scan.Length)
            {
                throw new InvalidDataException("The VC-3 alpha macroblock exceeds the raw coding size.");
            }
        }

        private static int ReadUnary(ref MsbBitReader bits, int digit, int limit)
        {
            int count = 0;
            while (bits.Read(1) == digit)
            {
                if (++count > limit)
                {
                    throw new InvalidDataException("The VC-3 alpha code exceeds its precision.");
                }
            }
            return count;
        }

        private static byte[] CreateScan()
        {
            const int size = 16;
            byte[] scan = new byte[size * size];
            int position = 0;
            for (int sum = 0; sum <= 2 * (size - 1); sum++)
            {
                int first = Math.Max(0, sum - size + 1), last = Math.Min(sum, size - 1);
                for (int i = first; i <= last; i++)
                {
                    int y = (sum & 1) == 0 ? first + last - i : i;
                    scan[position++] = (byte)(y * size + sum - y);
                }
            }
            return scan;
        }
    }
}
