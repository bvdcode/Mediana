// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly ref struct Av1InterpolationKernel
    {
        internal const int PositionBits = 10;
        internal const int UnitStep = 1 << PositionBits;
        internal const int MaximumTaps = 8;

        internal Av1InterpolationKernel(int filter, int position)
        {
            int phase = (position >> 6) & 15;
            ReadOnlySpan<short> coefficients = Av1InterpolationFilters.Values.Slice(
                (filter * 16 + phase) * MaximumTaps, MaximumTaps);
            int first = 0;
            int last = coefficients.Length - 1;
            while (coefficients[first] == 0) { first++; }
            while (coefficients[last] == 0) { last--; }
            Offset = first - 3;
            Coefficients = coefficients[first..(last + 1)];
        }

        internal int Offset { get; }
        internal ReadOnlySpan<short> Coefficients { get; }
    }
}
