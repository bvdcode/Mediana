// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.ProRes
{
    internal static class ProResSliceLayout
    {
        internal const int MacroblockSide = 16;
        internal const int MaximumSliceWidthLog = 3;
        internal const int MaximumSliceWidth = 1 << MaximumSliceWidthLog;

        internal static int Macroblocks(int samples) => (samples + MacroblockSide - 1) / MacroblockSide;

        internal static int Count(int columns, int rows, int desiredWidth)
            => (columns / desiredWidth + BitOperations.PopCount((uint)(columns % desiredWidth))) * rows;

        internal static int SliceWidth(int remaining, int desiredWidth)
            => remaining >= desiredWidth ? desiredWidth : 1 << BitOperations.Log2((uint)remaining);

        internal static int QuantizationScale(int index) => index <= 128 ? index : 128 + 4 * (index - 128);
    }
}
