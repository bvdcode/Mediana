// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Aac
{
    internal static partial class AacFourier
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void StorePairAvx(Span<Vector256<double>> target, ReadOnlySpan<int> reversed, int index,
            Vector256<double> a, Vector256<double> b, Vector256<double> c, Vector256<double> d)
        {
            StorePairAvx(target, reversed[index] / 2, reversed[index + 1] / 2, a, b, c, d);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void StorePairAvx(Span<Vector256<double>> target, int first, int second,
            Vector256<double> a, Vector256<double> b, Vector256<double> c, Vector256<double> d)
        {
            target[first] = Avx.Permute2x128(a, b, 0x20);
            target[first + 1] = Avx.Permute2x128(c, d, 0x20);
            target[second] = Avx.Permute2x128(a, b, 0x31);
            target[second + 1] = Avx.Permute2x128(c, d, 0x31);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void TransformRadixFourAvx(Span<Complex> values, ReadOnlySpan<Complex> stage, int quarter)
        {
            Span<double> samples = MemoryMarshal.Cast<Complex, double>(values);
            ref double source = ref MemoryMarshal.GetReference(samples);
            ref double factors = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<Complex, double>(stage));
            nuint stride = (nuint)(2 * quarter);
            nuint width = 4 * stride;
            for (nuint start = 0; start < (nuint)samples.Length; start += width)
            {
                for (nuint offset = 0; offset < stride; offset += (nuint)Vector256<double>.Count)
                {
                    nuint first = start + offset;
                    nuint second = first + stride;
                    nuint third = second + stride;
                    nuint fourth = third + stride;
                    Vector256<double> a = Vector256.LoadUnsafe(ref source, first);
                    Vector256<double> b = RotateAvx(Vector256.LoadUnsafe(ref source, second),
                        Vector256.LoadUnsafe(ref factors, stride + offset));
                    Vector256<double> c = RotateAvx(Vector256.LoadUnsafe(ref source, third),
                        Vector256.LoadUnsafe(ref factors, offset));
                    Vector256<double> d = RotateAvx(Vector256.LoadUnsafe(ref source, fourth),
                        Vector256.LoadUnsafe(ref factors, 2 * stride + offset));
                    ButterflyAvx(a, b, c, d, out a, out b, out c, out d);
                    a.StoreUnsafe(ref source, first);
                    b.StoreUnsafe(ref source, second);
                    c.StoreUnsafe(ref source, third);
                    d.StoreUnsafe(ref source, fourth);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void ButterflyAvx(Vector256<double> a, Vector256<double> b, Vector256<double> c, Vector256<double> d,
            out Vector256<double> first, out Vector256<double> second, out Vector256<double> third, out Vector256<double> fourth)
        {
            Vector256<double> evenSum = a + b;
            Vector256<double> evenDifference = a - b;
            Vector256<double> oddSum = c + d;
            Vector256<double> oddDifference = Avx.Permute(c - d, 0b0101) ^ Vector256.Create(0.0, -0.0, 0.0, -0.0);
            first = evenSum + oddSum;
            second = evenDifference + oddDifference;
            third = evenSum - oddSum;
            fourth = evenDifference - oddDifference;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void TransformRadixTwoAvx(Span<Complex> values, ReadOnlySpan<Complex> stage, int half)
        {
            ref double source = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<Complex, double>(values));
            ref double factors = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<Complex, double>(stage));
            nuint stride = (nuint)(2 * half);
            for (nuint offset = 0; offset < stride; offset += (nuint)Vector256<double>.Count)
            {
                Vector256<double> original = Vector256.LoadUnsafe(ref source, offset);
                Vector256<double> rotated = RotateAvx(Vector256.LoadUnsafe(ref source, stride + offset),
                    Vector256.LoadUnsafe(ref factors, offset));
                (original + rotated).StoreUnsafe(ref source, offset);
                (original - rotated).StoreUnsafe(ref source, stride + offset);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<double> RotateAvx(Vector256<double> value, Vector256<double> rotation)
        {
            Vector256<double> real = value * Avx.Permute(rotation, 0b0000);
            Vector256<double> imaginary = Avx.Permute(value, 0b0101) * Avx.Permute(rotation, 0b1111);
            return Avx.AddSubtract(real, imaginary);
        }
    }
}
