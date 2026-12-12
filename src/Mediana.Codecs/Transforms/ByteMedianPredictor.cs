// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Transforms
{
    internal static class ByteMedianPredictor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int Select(int left, int above, int gradient)
        {
            int difference = left - above;
            int swap = difference & (difference >> 31);
            int lower = above + swap;
            int upper = left - swap;
            int below = gradient - lower;
            gradient -= below & (below >> 31);
            int aboveUpper = upper - gradient;
            return gradient + (aboveUpper & (aboveUpper >> 31));
        }
    }
}
