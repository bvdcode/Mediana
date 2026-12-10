// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Hevc
{
    internal static class HevcByteInterpolationFilter
    {
        public static bool IsSupported => Ssse3.IsSupported;

        // Each lane applies a subset of taps whose positive sum is at most 88, so byte-domain sums fit in Int16.
        public static void Apply<T>(ReadOnlySpan<byte> source, int stride, ReadOnlySpan<short> taps, Span<T> output)
            where T : unmanaged, IBinaryInteger<T>
        {
            source = source[..checked(output.Length + (taps.Length - 1) * stride)];
            ref byte pixels = ref MemoryMarshal.GetReference(source);
            ref T destination = ref MemoryMarshal.GetReference(output);
            bool luma = taps.Length == 8;
            Vector128<sbyte> taps01 = Pair(taps[0], taps[1]);
            Vector128<sbyte> taps23 = Pair(taps[2], taps[3]);
            Vector128<sbyte> taps45 = luma ? Pair(taps[4], taps[5]) : default;
            Vector128<sbyte> taps67 = luma ? Pair(taps[6], taps[7]) : default;
            int column = 0;
            for (; column <= output.Length - Vector128<short>.Count; column += Vector128<short>.Count)
            {
                Vector128<short> sum = Sum(ref pixels, column, stride, luma, false, taps01, taps23, taps45, taps67);
                if (typeof(T) == typeof(short))
                {
                    sum.StoreUnsafe(ref Unsafe.As<T, short>(ref destination), (nuint)column);
                }
                else
                {
                    HevcInterpolationFilter.StoreEight(ref destination, column, Vector128.WidenLower(sum), Vector128.WidenUpper(sum));
                }
            }
            if (column <= output.Length - Vector128<int>.Count)
            {
                Vector128<short> sum = Sum(ref pixels, column, stride, luma, true, taps01, taps23, taps45, taps67);
                HevcInterpolationFilter.StoreFour(ref destination, column, Vector128.WidenLower(sum));
                column += Vector128<int>.Count;
            }
            for (; column < output.Length; column++)
            {
                int sum = 0;
                for (int tap = 0; tap < taps.Length; tap++)
                {
                    sum += Unsafe.Add(ref pixels, column + tap * stride) * taps[tap];
                }
                output[column] = T.CreateTruncating(sum);
            }
        }

        private static Vector128<sbyte> Pair(short first, short second) =>
            Vector128.ZipLower(Vector128.Create((sbyte)first), Vector128.Create((sbyte)second));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> Sum(ref byte pixels, int column, int stride, bool luma, bool four,
            Vector128<sbyte> taps01, Vector128<sbyte> taps23, Vector128<sbyte> taps45, Vector128<sbyte> taps67)
        {
            Vector128<short> sum = MultiplyPair(ref pixels, column, stride, taps01, four) +
                MultiplyPair(ref pixels, column + stride * 2, stride, taps23, four);
            if (luma)
            {
                sum += MultiplyPair(ref pixels, column + stride * 4, stride, taps45, four) +
                    MultiplyPair(ref pixels, column + stride * 6, stride, taps67, four);
            }
            return sum;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> MultiplyPair(ref byte pixels, int column, int stride, Vector128<sbyte> taps, bool four)
        {
            ref byte first = ref Unsafe.Add(ref pixels, column);
            ref byte second = ref Unsafe.Add(ref first, stride);
            Vector128<byte> samples = four
                ? Vector128.ZipLower(Vector128.CreateScalar(Unsafe.ReadUnaligned<uint>(ref first)).AsByte(),
                    Vector128.CreateScalar(Unsafe.ReadUnaligned<uint>(ref second)).AsByte())
                : Vector128.ZipLower(Vector64.LoadUnsafe(ref first).ToVector128Unsafe(),
                    Vector64.LoadUnsafe(ref second).ToVector128Unsafe());
            return Ssse3.MultiplyAddAdjacent(samples, taps);
        }
    }
}
