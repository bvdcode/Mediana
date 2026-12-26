// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Av1
{
    internal readonly ref struct Av1WienerVerticalRows
    {
        internal readonly ReadOnlySpan<int> First;
        internal readonly ReadOnlySpan<int> Second;
        internal readonly ReadOnlySpan<int> Third;
        internal readonly ReadOnlySpan<int> Center;
        internal readonly ReadOnlySpan<int> Fifth;
        internal readonly ReadOnlySpan<int> Sixth;
        internal readonly ReadOnlySpan<int> Seventh;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Av1WienerVerticalRows(ReadOnlySpan<int> intermediate, int row, int width)
        {
            First = intermediate.Slice(row * width, width);
            Second = intermediate.Slice((row + 1) * width, width);
            Third = intermediate.Slice((row + 2) * width, width);
            Center = intermediate.Slice((row + 3) * width, width);
            Fifth = intermediate.Slice((row + 4) * width, width);
            Sixth = intermediate.Slice((row + 5) * width, width);
            Seventh = intermediate.Slice((row + 6) * width, width);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Sum(int column, Av1RestorationUnit unit, int center)
        {
            return (First[column] + Seventh[column]) * unit.V0
                + (Second[column] + Sixth[column]) * unit.V1
                + (Third[column] + Fifth[column]) * unit.V2
                + Center[column] * center;
        }
    }
}
