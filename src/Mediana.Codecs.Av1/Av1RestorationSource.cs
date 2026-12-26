// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Av1
{
    internal readonly ref struct Av1RestorationSource<T>(ReadOnlySpan<T> rows, ReadOnlySpan<T> boundaries, int stride, int width, int height, int firstRow, int stripe, int stripeSize) where T : unmanaged, IBinaryInteger<T>
    {
        private readonly ReadOnlySpan<T> originalRows = rows;
        private readonly ReadOnlySpan<T> savedBoundaries = boundaries;
        private readonly int stripeStart = stripe * stripeSize - stripeSize / 8;
        private readonly int stripeEnd = (stripe + 1) * stripeSize - stripeSize / 8;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Center(int x, int y) => int.CreateTruncating(originalRows[(y - firstRow + 3) * stride + x]);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Sample(int x, int y)
        {
            ReadOnlySpan<T> row = Row(y);
            int column = x;
            if (column < 0) { column = 0; }
            else if (column >= width) { column = width - 1; }
            return int.CreateTruncating(row[column]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ReadOnlySpan<T> Row(int y)
        {
            if (y < 0) { y = 0; }
            else if (y >= height) { y = height - 1; }
            if (y < stripeStart)
            {
                int line = Math.Max(y, stripeStart - 2) - stripeStart + 2;
                return savedBoundaries.Slice(((stripe - 1) * 4 + line) * stride, width);
            }
            if (y >= stripeEnd)
            {
                int line = Math.Min(y, stripeEnd + 1) - stripeEnd + 2;
                return savedBoundaries.Slice((stripe * 4 + line) * stride, width);
            }
            return originalRows.Slice((y - firstRow + 3) * stride, width);
        }
    }
}
