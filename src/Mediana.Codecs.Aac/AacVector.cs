// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Aac
{
    internal static class AacVector
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<double> SwapPairs(Vector256<double> value)
        {
            return Avx.IsSupported
                ? Avx.Permute2x128(value, value, 1)
                : Vector256.Create(value.GetUpper(), value.GetLower());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<double> PairEvenOdd(Vector256<double> a, Vector256<double> b)
        {
            if (Avx.IsSupported)
            {
                return Avx.Shuffle(a, b, 0b1010);
            }
            if (Sse2.IsSupported)
            {
                return Vector256.Create(Sse2.Shuffle(a.GetLower(), b.GetLower(), 0b10),
                    Sse2.Shuffle(a.GetUpper(), b.GetUpper(), 0b10));
            }
            return Vector256.Create(a[0], b[1], a[2], b[3]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<double> PairOddEven(Vector256<double> a, Vector256<double> b)
        {
            if (Avx.IsSupported)
            {
                return Avx.Shuffle(a, b, 0b0101);
            }
            if (Sse2.IsSupported)
            {
                return Vector256.Create(Sse2.Shuffle(a.GetLower(), b.GetLower(), 0b01),
                    Sse2.Shuffle(a.GetUpper(), b.GetUpper(), 0b01));
            }
            return Vector256.Create(a[1], b[0], a[3], b[2]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<double> Reverse(Vector256<double> value)
        {
            if (Avx2.IsSupported)
            {
                return Avx2.Permute4x64(value, 0b00011011);
            }
            return Vector256.Create(SwapComponents(value.GetUpper()), SwapComponents(value.GetLower()));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<double> LowerPair(Vector256<double> a, Vector256<double> b)
        {
            if (Avx.IsSupported)
            {
                return Avx.Permute2x128(a, b, 0x20);
            }
            return Vector256.Create(a.GetLower(), b.GetLower());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<double> UpperPair(Vector256<double> a, Vector256<double> b)
        {
            if (Avx.IsSupported)
            {
                return Avx.Permute2x128(a, b, 0x31);
            }
            return Vector256.Create(a.GetUpper(), b.GetUpper());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<double> SwapComponents(Vector128<double> value) => Vector128.Shuffle(value, Vector128.Create(1L, 0L));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<double> SwapComponents(Vector256<double> value)
        {
            if (Avx.IsSupported)
            {
                return Avx.Permute(value, 0b0101);
            }
            return Vector256.Create(SwapComponents(value.GetLower()), SwapComponents(value.GetUpper()));
        }
    }
}
