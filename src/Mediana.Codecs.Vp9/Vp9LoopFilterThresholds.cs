// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vp9
{
    internal readonly struct Vp9LoopFilterThresholds
    {
        internal Vp9LoopFilterThresholds(int level, int limit, int depth)
        {
            Flatness = 1 << (depth - 8);
            Boundary = (2 * (level + 2) + limit) * Flatness;
            Interior = limit * Flatness;
            HighVariance = (level >> 4) * Flatness;
            Midpoint = 1 << (depth - 1);
        }

        internal int Flatness { get; }
        internal int Boundary { get; }
        internal int Interior { get; }
        internal int HighVariance { get; }
        internal int Midpoint { get; }
    }
}
