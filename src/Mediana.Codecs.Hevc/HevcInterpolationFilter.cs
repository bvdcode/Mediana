// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Hevc
{
    internal static class HevcInterpolationFilter
    {
        public static void Apply<TSource, TOutput>(ReadOnlySpan<TSource> source, int stride, ReadOnlySpan<short> taps,
            int shift, Span<TOutput> output)
            where TSource : unmanaged, IBinaryInteger<TSource>
            where TOutput : unmanaged, IBinaryInteger<TOutput>
        {
            if (typeof(TSource) == typeof(short))
            {
                Apply<TOutput>(MemoryMarshal.Cast<TSource, short>(source), stride, taps, shift, output);
            }
            else if (typeof(TSource) == typeof(int) && typeof(TOutput) == typeof(int))
            {
                ApplyWide(MemoryMarshal.Cast<TSource, int>(source), stride, taps, shift, MemoryMarshal.Cast<TOutput, int>(output));
            }
            else
            {
                throw new NotSupportedException("Unsupported HEVC interpolation storage type.");
            }
        }

        public static void Apply<T>(ReadOnlySpan<short> source, int stride, ReadOnlySpan<short> taps, int shift, Span<T> output)
            where T : unmanaged, IBinaryInteger<T>
        {
            source = source[..checked(output.Length + (taps.Length - 1) * stride)];
            ref short samples = ref MemoryMarshal.GetReference(source);
            ref T destination = ref MemoryMarshal.GetReference(output);
            int column = 0;
            if (Vector128.IsHardwareAccelerated && output.Length >= Vector128<int>.Count)
            {
                Vector128<short> taps01 = Pair(taps[0], taps[1]);
                Vector128<short> taps23 = Pair(taps[2], taps[3]);
                bool luma = taps.Length == 8;
                Vector128<short> taps45 = luma ? Pair(taps[4], taps[5]) : default;
                Vector128<short> taps67 = luma ? Pair(taps[6], taps[7]) : default;
                int stride2 = stride * 2;
                int stride4 = stride * 4;
                int stride6 = stride * 6;
                for (; column <= output.Length - Vector128<short>.Count; column += Vector128<short>.Count)
                {
                    Vector128<int> low = default, high = default;
                    AddPair(ref samples, column, stride, taps01, ref low, ref high);
                    AddPair(ref samples, column + stride2, stride, taps23, ref low, ref high);
                    if (luma)
                    {
                        AddPair(ref samples, column + stride4, stride, taps45, ref low, ref high);
                        AddPair(ref samples, column + stride6, stride, taps67, ref low, ref high);
                    }
                    StoreEight(ref destination, column, low >> shift, high >> shift);
                }
                if (column <= output.Length - Vector128<int>.Count)
                {
                    Vector128<int> sum = PairFour(ref samples, column, stride, taps01) +
                        PairFour(ref samples, column + stride2, stride, taps23);
                    if (luma)
                    {
                        sum += PairFour(ref samples, column + stride4, stride, taps45) +
                            PairFour(ref samples, column + stride6, stride, taps67);
                    }
                    StoreFour(ref destination, column, sum >> shift);
                    column += Vector128<int>.Count;
                }
            }
            for (; column < output.Length; column++)
            {
                int sum = 0;
                for (int tap = 0; tap < taps.Length; tap++)
                {
                    sum += Unsafe.Add(ref samples, column + tap * stride) * taps[tap];
                }
                output[column] = T.CreateTruncating(sum >> shift);
            }
        }

        private static void ApplyWide(ReadOnlySpan<int> source, int stride, ReadOnlySpan<short> taps, int shift, Span<int> output)
        {
            source = source[..checked(output.Length + (taps.Length - 1) * stride)];
            ref int samples = ref MemoryMarshal.GetReference(source);
            ref int destination = ref MemoryMarshal.GetReference(output);
            int column = 0;
            if (Vector128.IsHardwareAccelerated)
            {
                for (; column <= output.Length - Vector128<int>.Count; column += Vector128<int>.Count)
                {
                    Vector128<int> sum = default;
                    for (int tap = 0; tap < taps.Length; tap++)
                    {
                        sum += Vector128.LoadUnsafe(ref samples, (nuint)(column + tap * stride)) * taps[tap];
                    }
                    (sum >> shift).StoreUnsafe(ref destination, (nuint)column);
                }
            }
            for (; column < output.Length; column++)
            {
                int sum = 0;
                for (int tap = 0; tap < taps.Length; tap++)
                {
                    sum += Unsafe.Add(ref samples, column + tap * stride) * taps[tap];
                }
                output[column] = sum >> shift;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> Pair(short first, short second) =>
            Vector128.Create(first, second, first, second, first, second, first, second);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void AddPair(ref short samples, int column, int stride, Vector128<short> taps,
            ref Vector128<int> low, ref Vector128<int> high)
        {
            Vector128<short> first = Vector128.LoadUnsafe(ref samples, (nuint)column);
            Vector128<short> second = Vector128.LoadUnsafe(ref samples, (nuint)(column + stride));
            if (Sse2.IsSupported)
            {
                low += Sse2.MultiplyAddAdjacent(Sse2.UnpackLow(first, second), taps);
                high += Sse2.MultiplyAddAdjacent(Sse2.UnpackHigh(first, second), taps);
            }
            else
            {
                int firstTap = taps.GetElement(0);
                int secondTap = taps.GetElement(1);
                low += Vector128.WidenLower(first) * firstTap + Vector128.WidenLower(second) * secondTap;
                high += Vector128.WidenUpper(first) * firstTap + Vector128.WidenUpper(second) * secondTap;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> PairFour(ref short samples, int column, int stride, Vector128<short> taps)
        {
            Vector128<short> first = Vector64.LoadUnsafe(ref samples, (nuint)column).ToVector128Unsafe();
            Vector128<short> second = Vector64.LoadUnsafe(ref samples, (nuint)(column + stride)).ToVector128Unsafe();
            return Sse2.IsSupported
                ? Sse2.MultiplyAddAdjacent(Sse2.UnpackLow(first, second), taps)
                : Vector128.WidenLower(first) * taps.GetElement(0) + Vector128.WidenLower(second) * taps.GetElement(1);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void StoreEight<T>(ref T destination, int column, Vector128<int> low, Vector128<int> high)
            where T : unmanaged, IBinaryInteger<T>
        {
            if (typeof(T) == typeof(short))
            {
                Vector128.Narrow(low, high).StoreUnsafe(ref Unsafe.As<T, short>(ref destination), (nuint)column);
            }
            else if (typeof(T) == typeof(int))
            {
                ref int samples = ref Unsafe.As<T, int>(ref destination);
                low.StoreUnsafe(ref samples, (nuint)column);
                high.StoreUnsafe(ref samples, (nuint)(column + Vector128<int>.Count));
            }
            else
            {
                throw new NotSupportedException("Unsupported HEVC interpolation destination type.");
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void StoreFour<T>(ref T destination, int column, Vector128<int> values)
            where T : unmanaged, IBinaryInteger<T>
        {
            if (typeof(T) == typeof(short))
            {
                Vector128.Narrow(values, values).GetLower().StoreUnsafe(ref Unsafe.As<T, short>(ref destination), (nuint)column);
            }
            else if (typeof(T) == typeof(int))
            {
                values.StoreUnsafe(ref Unsafe.As<T, int>(ref destination), (nuint)column);
            }
            else
            {
                throw new NotSupportedException("Unsupported HEVC interpolation destination type.");
            }
        }
    }
}
