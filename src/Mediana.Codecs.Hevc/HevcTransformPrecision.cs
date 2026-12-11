// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Hevc
{
    internal readonly record struct HevcTransformPrecision(int bitDepth, bool extended)
    {
        public int BitDepth { get; } = bitDepth;
        public bool Extended { get; } = extended;
        public int Log2CoefficientRange { get; } = extended ? Math.Max(15, bitDepth + 6) : 15;
        public int ResidualShift { get; } = Math.Max(20 - bitDepth, extended ? 11 : 0);
        public int MinimumCoefficient => -(1 << Log2CoefficientRange);
        public int MaximumCoefficient => (1 << Log2CoefficientRange) - 1;
    }
}
