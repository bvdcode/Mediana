// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Processing
{
    /// <summary>Opaque full-range RGB bytes in the source primaries and transfer function.
    /// Straight alpha is applied to encoded samples before chroma reduction and resizing.</summary>
    public readonly record struct VideoBackgroundColor(byte Red, byte Green, byte Blue)
    {
        public static VideoBackgroundColor Black => default;

        internal static int Blend(int value, int background, int coverage, int maximum)
        {
            if (coverage == maximum) { return value; }
            return (int)(((long)value * coverage + (long)background * (maximum - coverage) + maximum / 2) / maximum);
        }
    }
}
