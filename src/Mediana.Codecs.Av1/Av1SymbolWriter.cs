// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal struct Av1SymbolWriter(Av1EncodedBuffer destination)
    {
        private long low;
        private int range = Av1Cdf.Top;
        private int pendingShifts;
        private readonly int start = destination.Length;

        internal void WriteSymbol(scoped Span<ushort> cdf, int symbol)
        {
            int count = cdf.Length - 1;
            int upper = symbol == 0 ? range : Av1Cdf.Boundary(range, cdf[symbol - 1], count - symbol);
            int lower = Av1Cdf.Boundary(range, cdf[symbol], count - symbol - 1);
            WriteInterval(upper, lower);
            Av1Cdf.Update(cdf, symbol);
        }

        internal void WriteBit(bool bit)
        {
            int midpoint = Av1Cdf.Boundary(range, Av1Cdf.Top / 2, 1);
            if (bit) { WriteInterval(midpoint, 0); }
            else { WriteInterval(range, midpoint); }
        }

        internal void WriteLiteral(int value, int width)
        {
            for (int shift = width - 1; shift >= 0; shift--)
            {
                WriteBit(((value >> shift) & 1) != 0);
            }
        }

        internal void Finish()
        {
            // Select the first point in the final interval whose last meaningful bit is one.
            const int half = Av1Cdf.Top / 2;
            low = ((low + half - 1) & -Av1Cdf.Top) | half;
            while (pendingShifts >= 0) { FlushByte(); }
        }

        private void WriteInterval(int upper, int lower)
        {
            int width = upper - lower;
            int shift = 15 - BitOperations.Log2((uint)width);
            low = (low + range - upper) << shift;
            range = width << shift;
            pendingShifts += shift;
            while (pendingShifts >= 9) { FlushByte(); }
        }

        private void FlushByte()
        {
            int precision = pendingShifts + 7;
            int value = (int)(low >> precision);
            low &= (1L << precision) - 1;
            pendingShifts -= 8;
            if (value > byte.MaxValue)
            {
                destination.PropagateCarry(start);
            }
            destination.WriteByte((byte)value);
        }
    }
}
