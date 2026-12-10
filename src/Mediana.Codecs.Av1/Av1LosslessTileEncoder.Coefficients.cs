// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal ref partial struct Av1LosslessTileEncoder
    {
        private byte WriteCoefficients(int plane, scoped ReadOnlySpan<int> coefficients, byte top, byte prior)
        {
            ReadOnlySpan<ushort> scan = Av1CoefficientTables.Scan(4, 4);
            int end = scan.Length;
            while (end > 0 && coefficients[scan[end - 1]] == 0) { end--; }
            bool luma = plane == 0;
            int skipContext = Av1CoefficientNeighbors.SkipContext(luma, !luma, top & 63, prior & 63);
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.AllZeroOffset + skipContext * 3, 3), end == 0 ? 1 : 0);
            if (end == 0) { return 0; }

            int planeType = luma ? 0 : 1;
            WriteEnd(end, planeType);
            Span<int> levels = stackalloc int[16];
            levels.Clear();
            int total = 0;
            for (int ordinal = end - 1; ordinal >= 0; ordinal--)
            {
                int position = scan[ordinal];
                int level = Math.Abs(coefficients[position]);
                WriteMagnitude(levels, position, level, ordinal, end, planeType);
                levels[position] = level;
                total += level;
            }
            for (int ordinal = 0; ordinal < end; ordinal++)
            {
                int position = scan[ordinal];
                int level = levels[position];
                if (level == 0) { continue; }
                bool negative = coefficients[position] < 0;
                if (ordinal == 0)
                {
                    int difference = Sign(top) + Sign(prior);
                    int signContext = difference switch { < 0 => 1, > 0 => 2, _ => 0 };
                    int offset = Av1DefaultCdfs.DcSignOffset + planeType * 9 + signContext * 3;
                    symbols.WriteSymbol(probabilities.Slice(offset, 3), negative ? 1 : 0);
                }
                else
                {
                    symbols.WriteBit(negative);
                }
                if (level > 14)
                {
                    int escape = level - 14;
                    int prefix = BitOperations.Log2((uint)escape);
                    symbols.WriteLiteral(0, prefix);
                    symbols.WriteLiteral(escape, prefix + 1);
                }
            }
            int dc = coefficients[0] switch { < 0 => 1, > 0 => 2, _ => 0 };
            return (byte)(Math.Min(total, 63) | (dc << 6));
        }

        private static int Sign(byte context) => (context >> 6) switch { 1 => -1, 2 => 1, _ => 0 };

        private void WriteEnd(int end, int planeType)
        {
            int point = end <= 2 ? end : BitOperations.Log2((uint)(end - 1)) + 2;
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.Eob16Offset + planeType * 12, 6), point - 1);
            if (point > 2)
            {
                int shift = point - 3;
                int extra = end - (1 << (point - 2)) - 1;
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.EobExtraOffset + planeType * 27 + shift * 3, 3), extra >> shift);
                symbols.WriteLiteral(extra, shift);
            }
        }

        private void WriteMagnitude(scoped ReadOnlySpan<int> levels, int position, int level, int ordinal, int end, int planeType)
        {
            if (ordinal == end - 1)
            {
                int context = ordinal switch { 0 => 0, <= 2 => 1, <= 4 => 2, _ => 3 };
                int offset = Av1DefaultCdfs.CoeffBaseEobOffset + planeType * 16 + context * 4;
                symbols.WriteSymbol(probabilities.Slice(offset, 4), Math.Min(level, 3) - 1);
            }
            else
            {
                int context = Av1CoefficientNeighbors.BaseContext(levels, position, 0, Transform);
                int offset = Av1DefaultCdfs.CoeffBaseOffset + planeType * 210 + context * 5;
                symbols.WriteSymbol(probabilities.Slice(offset, 5), Math.Min(level, 3));
            }
            if (level > 2)
            {
                int context = Av1CoefficientNeighbors.RangeContext(levels, position, 0, Transform);
                Span<ushort> cdf = probabilities.Slice(Av1DefaultCdfs.CoeffBrOffset + planeType * 105 + context * 5, 5);
                int remaining = level - 3;
                for (int index = 0; index < 4; index++)
                {
                    int extra = Math.Min(remaining, 3);
                    symbols.WriteSymbol(cdf, extra);
                    if (extra < 3) { break; }
                    remaining -= extra;
                }
            }
        }
    }
}
