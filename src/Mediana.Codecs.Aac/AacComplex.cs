// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<double> Multiply(Vector256<double> value, Vector256<double> rotation)
        {
            if (!Avx.IsSupported)
            {
                return Vector256.Create(Multiply(value.GetLower(), rotation.GetLower()), Multiply(value.GetUpper(), rotation.GetUpper()));
            }
            Vector256<double> real = value * Avx.Permute(rotation, 0b0000);
            Vector256<double> imaginary = Avx.Permute(value, 0b0101) * Avx.Permute(rotation, 0b1111);
            return Avx.AddSubtract(real, imaginary);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<double> Multiply(Vector128<double> value, Vector128<double> rotation)
        {
            Vector128<double> real = value * Vector128.Shuffle(rotation, Vector128.Create(0L));
            Vector128<double> imaginary = AacVector.SwapComponents(value) * Vector128.Shuffle(rotation, Vector128.Create(1L));
            if (Sse3.IsSupported)
            {
                return Sse3.AddSubtract(real, imaginary);
            }
            return real + (imaginary ^ Vector128.Create(-0.0, 0.0));
        }
    }
}
