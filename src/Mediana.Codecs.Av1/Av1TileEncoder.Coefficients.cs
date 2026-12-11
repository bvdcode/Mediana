// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal ref partial struct Av1TileEncoder
    {
        private const int BaseLevelShift = 8;

        private byte WriteCoefficients(int plane, scoped ReadOnlySpan<int> coefficients, byte top, byte prior, int log, int mode = DcMode,
            bool inter = false)
        {
            int side = 1 << log;
            int sizeContext = log - 2;
            ReadOnlySpan<ushort> scan = Av1CoefficientTables.Scan(side, side);
            int end = scan.Length;
            while (end > 0 && coefficients[scan[end - 1]] == 0) { end--; }
            bool luma = plane == 0;
            int skipContext = Av1CoefficientNeighbors.SkipContext(luma, !luma || side == 8, top & 63, prior & 63);
            int skipOffset = Av1DefaultCdfs.AllZeroOffset + sizeContext * 39 + skipContext * 3;
            symbols.WriteSymbol(probabilities.Slice(skipOffset, 3), end == 0 ? 1 : 0);
            if (end == 0) { return 0; }

            int planeType = luma ? 0 : 1;
            if (luma && quantizerIndex != 0)
            {
                if (inter)
                {
                    symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.InterTx3Offset + sizeContext * 3, 3), 1); // DCT_DCT
                }
                else
                {
                    int transformOffset = Av1DefaultCdfs.IntraTx2Offset + (sizeContext * 13 + mode) * 6;
                    symbols.WriteSymbol(probabilities.Slice(transformOffset, 6), 1); // DCT_DCT
                }
            }
            WriteEnd(end, planeType, sizeContext);
            int levelStride = side * 2;
            Span<ushort> levels = stackalloc ushort[levelStride * (side + 2)];
            levels.Clear();
            int total = 0;
            for (int ordinal = end - 1; ordinal >= 0; ordinal--)
            {
                int position = scan[ordinal];
                int level = Math.Abs(coefficients[position]);
                WriteMagnitude(levels, position, level, ordinal, end, planeType, log);
                total += level;
            }
            for (int ordinal = 0; ordinal < end; ordinal++)
            {
                int position = scan[ordinal];
                int level = Math.Abs(coefficients[position]);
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

        private void WriteEnd(int end, int planeType, int sizeContext)
        {
            int point = end <= 2 ? end : BitOperations.Log2((uint)(end - 1)) + 2;
            int alphabet = 6 + 2 * sizeContext;
            int eobOffset = sizeContext == 0 ? Av1DefaultCdfs.Eob16Offset : Av1DefaultCdfs.Eob64Offset;
            symbols.WriteSymbol(probabilities.Slice(eobOffset + planeType * 2 * alphabet, alphabet), point - 1);
            if (point > 2)
            {
                int shift = point - 3;
                int extra = end - (1 << (point - 2)) - 1;
                int offset = Av1DefaultCdfs.EobExtraOffset + sizeContext * 54 + planeType * 27 + shift * 3;
                symbols.WriteSymbol(probabilities.Slice(offset, 3), extra >> shift);
                symbols.WriteLiteral(extra, shift);
            }
        }

        private void WriteMagnitude(scoped Span<ushort> levels, int position, int level, int ordinal, int end, int planeType, int log)
        {
            int side = 1 << log;
            int sizeContext = log - 2;
            int levelStride = side * 2;
            int row = position >> log;
            int column = position & (side - 1);
            int address = row * levelStride + column;
            int neighbors = levels[address + 1] + levels[address + levelStride] + levels[address + levelStride + 1];
            if (ordinal == end - 1)
            {
                int area = side * side;
                int context = ordinal == 0 ? 0 : ordinal <= area / 8 ? 1 : ordinal <= area / 4 ? 2 : 3;
                int offset = Av1DefaultCdfs.CoeffBaseEobOffset + sizeContext * 32 + planeType * 16 + context * 4;
                symbols.WriteSymbol(probabilities.Slice(offset, 4), Math.Min(level, 3) - 1);
            }
            else
            {
                int context = 0;
                if (position != 0)
                {
                    int magnitude = (neighbors + levels[address + 2] + levels[address + levelStride * 2]) >> BaseLevelShift;
                    context = Math.Min((magnitude + 1) >> 1, 4) + Av1CoefficientTables.BaseOffset(sizeContext, row, column);
                }
                int offset = Av1DefaultCdfs.CoeffBaseOffset + sizeContext * 420 + planeType * 210 + context * 5;
                symbols.WriteSymbol(probabilities.Slice(offset, 5), Math.Min(level, 3));
            }
            if (level > 2)
            {
                int magnitude = neighbors & byte.MaxValue;
                int context = Math.Min((magnitude + 1) >> 1, 6);
                if (position != 0)
                {
                    context += (row | column) < 2 ? 7 : 14;
                }
                int offset = Av1DefaultCdfs.CoeffBrOffset + sizeContext * 210 + planeType * 105 + context * 5;
                Span<ushort> cdf = probabilities.Slice(offset, 5);
                int remaining = level - 3;
                for (int index = 0; index < 4; index++)
                {
                    int extra = Math.Min(remaining, 3);
                    symbols.WriteSymbol(cdf, extra);
                    if (extra < 3) { break; }
                    remaining -= extra;
                }
            }
            // The zero border supplies off-block neighbors. The two fields sum independently.
            levels[address] = (ushort)(Math.Min(level, 15) | (Math.Min(level, 3) << BaseLevelShift));
        }
    }
}
