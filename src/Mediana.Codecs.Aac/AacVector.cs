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
