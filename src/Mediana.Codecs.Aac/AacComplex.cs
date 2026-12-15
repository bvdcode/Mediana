// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Aac
{
    internal static class AacComplex
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Complex Scale(Complex value, double factor) => new(value.Real * factor, value.Imaginary * factor);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Complex Multiply(Complex left, Complex right) => new(
            left.Real * right.Real - left.Imaginary * right.Imaginary,
            left.Real * right.Imaginary + left.Imaginary * right.Real);
    }
}
