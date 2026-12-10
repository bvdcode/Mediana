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
        private static readonly Vector128<byte> Adjacent = Vector128.Create(
            (byte)0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8);
        private static readonly Vector128<byte> Adjacent2 = Adjacent + Vector128.Create((byte)2);
        private static readonly Vector128<byte> Adjacent4 = Adjacent + Vector128.Create((byte)4);
        private static readonly Vector128<byte> Adjacent6 = Adjacent + Vector128.Create((byte)6);

        public static bool IsSupported => Ssse3.IsSupported;

        // Each lane applies a subset of taps whose positive sum is at most 88, so byte-domain sums fit in Int16.
        public static void Apply<T>(ReadOnlySpan<byte> source, int stride, HevcInterpolationTaps taps, Span<T> output)
            where T : unmanaged, IBinaryInteger<T>
        {
            if (typeof(T) != typeof(short) && typeof(T) != typeof(int))
            {
                throw new NotSupportedException("Unsupported HEVC interpolation destination type.");
            }
            int required = checked(output.Length + (taps.Length - 1) * stride);
            if ((uint)required > (uint)source.Length) { throw new ArgumentOutOfRangeException(nameof(source)); }
            ref byte pixels = ref MemoryMarshal.GetReference(source);
            ref T destination = ref MemoryMarshal.GetReference(output);
            bool luma = taps.Length == 8;
            Vector128<sbyte> taps01 = taps.Byte01;
            Vector128<sbyte> taps23 = taps.Byte23;
            Vector128<sbyte> taps45 = taps.Byte45;
            Vector128<sbyte> taps67 = taps.Byte67;
            int column = 0;
            if (stride == 1 && output.Length >= Vector128<int>.Count && source.Length >= Vector128<byte>.Count)
            {
                column = ApplyHorizontal(ref pixels, source.Length, ref destination, output.Length, luma, taps01, taps23, taps45, taps67);
            }
            for (; column <= output.Length - Vector128<short>.Count; column += Vector128<short>.Count)
            {
                Vector128<short> sum = Sum(ref pixels, column, stride, luma, false, taps01, taps23, taps45, taps67);
                StoreEight(ref destination, column, sum);
            }
            if (column <= output.Length - Vector128<int>.Count)
            {
                Vector128<short> sum = Sum(ref pixels, column, stride, luma, true, taps01, taps23, taps45, taps67);
                HevcInterpolationFilter.StoreFour(ref destination, column, Vector128.WidenLower(sum));
                column += Vector128<int>.Count;
            }
            ReadOnlySpan<short> weights = taps.Weights;
            for (; column < output.Length; column++)
            {
                int sum = 0;
                for (int tap = 0; tap < weights.Length; tap++)
                {
                    sum += Unsafe.Add(ref pixels, column + tap * stride) * weights[tap];
                }
                output[column] = T.CreateTruncating(sum);
            }
        }

        private static int ApplyHorizontal<T>(ref byte pixels, int sourceLength, ref T destination, int width, bool luma,
            Vector128<sbyte> taps01, Vector128<sbyte> taps23, Vector128<sbyte> taps45, Vector128<sbyte> taps67)
            where T : unmanaged, IBinaryInteger<T>
        {
            int column = 0;
            int lastNarrow = Math.Min(width - Vector128<short>.Count, sourceLength - Vector128<byte>.Count);
            for (; column <= lastNarrow; column += Vector128<short>.Count)
            {
                Vector128<byte> window = Vector128.LoadUnsafe(ref pixels, (nuint)column);
                StoreEight(ref destination, column, HorizontalSum(window, luma, taps01, taps23, taps45, taps67));
            }
            if (column <= width - Vector128<int>.Count && column <= sourceLength - Vector128<byte>.Count)
            {
                Vector128<byte> window = Vector128.LoadUnsafe(ref pixels, (nuint)column);
                Vector128<short> sum = HorizontalSum(window, luma, taps01, taps23, taps45, taps67);
                HevcInterpolationFilter.StoreFour(ref destination, column, Vector128.WidenLower(sum));
                column += Vector128<int>.Count;
            }
            return column;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> HorizontalSum(Vector128<byte> window, bool luma,
            Vector128<sbyte> taps01, Vector128<sbyte> taps23, Vector128<sbyte> taps45, Vector128<sbyte> taps67)
        {
            Vector128<short> sum = Ssse3.MultiplyAddAdjacent(Ssse3.Shuffle(window, Adjacent), taps01) +
                Ssse3.MultiplyAddAdjacent(Ssse3.Shuffle(window, Adjacent2), taps23);
            if (luma)
            {
                sum += Ssse3.MultiplyAddAdjacent(Ssse3.Shuffle(window, Adjacent4), taps45) +
                    Ssse3.MultiplyAddAdjacent(Ssse3.Shuffle(window, Adjacent6), taps67);
            }
            return sum;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreEight<T>(ref T destination, int column, Vector128<short> sum) where T : unmanaged, IBinaryInteger<T>
        {
            if (typeof(T) == typeof(short))
            {
                sum.StoreUnsafe(ref Unsafe.As<T, short>(ref destination), (nuint)column);
            }
            else
            {
                HevcInterpolationFilter.StoreEight(ref destination, column, Vector128.WidenLower(sum), Vector128.WidenUpper(sum));
            }
        }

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
