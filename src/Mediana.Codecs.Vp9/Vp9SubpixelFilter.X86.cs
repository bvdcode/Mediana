// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Vp9
{
    internal static partial class Vp9SubpixelFilter
    {
        private static int ApplyX86<T>(ReadOnlySpan<T> source, Span<T> output, int tapStep,
            ReadOnlySpan<short> coefficients, int maximum) where T : unmanaged
        {
            if (output.Length < Vector128<int>.Count)
            {
                return 0;
            }
            Vector128<short> pairs01 = DuplicatePair(coefficients[0], coefficients[1]);
            Vector128<short> pairs23 = DuplicatePair(coefficients[2], coefficients[3]);
            Vector128<short> pairs45 = DuplicatePair(coefficients[4], coefficients[5]);
            Vector128<short> pairs67 = DuplicatePair(coefficients[6], coefficients[7]);
            Vector128<short> limit = Vector128.Create((short)maximum);
            int stride2 = tapStep * 2;
            int stride4 = tapStep * 4;
            int stride6 = tapStep * 6;
            ref T samples = ref MemoryMarshal.GetReference(source);
            ref T destination = ref MemoryMarshal.GetReference(output);
            int column = 0;
            if (Avx2.IsSupported && output.Length >= Vector256<int>.Count)
            {
                Vector256<short> taps01 = Vector256.Create(pairs01, pairs01);
                Vector256<short> taps23 = Vector256.Create(pairs23, pairs23);
                Vector256<short> taps45 = Vector256.Create(pairs45, pairs45);
                Vector256<short> taps67 = Vector256.Create(pairs67, pairs67);
                Vector256<int> rounding = Vector256.Create(Rounding);
                for (; column <= output.Length - Vector256<int>.Count; column += Vector256<int>.Count)
                {
                    Vector256<int> sum = rounding + PairEight(ref samples, column, tapStep, taps01) +
                        PairEight(ref samples, column + stride2, tapStep, taps23) +
                        PairEight(ref samples, column + stride4, tapStep, taps45) +
                        PairEight(ref samples, column + stride6, tapStep, taps67);
                    Vector256<int> rounded = sum >> FilterBits;
                    Vector128<short> words = Clip(Sse2.PackSignedSaturate(rounded.GetLower(), rounded.GetUpper()), limit);
                    StoreEightX86(ref destination, column, words);
                }
            }
            Vector128<int> roundingFour = Vector128.Create(Rounding);
            for (; column <= output.Length - Vector128<int>.Count; column += Vector128<int>.Count)
            {
                Vector128<int> sum = roundingFour + PairFour(ref samples, column, tapStep, pairs01) +
                    PairFour(ref samples, column + stride2, tapStep, pairs23) +
                    PairFour(ref samples, column + stride4, tapStep, pairs45) +
                    PairFour(ref samples, column + stride6, tapStep, pairs67);
                Vector128<short> words = Clip(Sse2.PackSignedSaturate(sum >> FilterBits, Vector128<int>.Zero), limit);
                StoreFourX86(ref destination, column, words);
            }
            return column;
        }

        private static Vector128<short> DuplicatePair(short first, short second) =>
            Vector128.Create((ushort)first | second << 16).AsInt16();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> PairFour<T>(ref T samples, int column, int stride, Vector128<short> taps)
            where T : unmanaged
        {
            if (typeof(T) == typeof(byte))
            {
                Vector128<byte> first = LoadFourBytes(ref samples, column);
                Vector128<byte> second = LoadFourBytes(ref samples, column + stride);
                Vector128<short> pairs = Vector128.WidenLower(Sse2.UnpackLow(first, second)).AsInt16();
                return Sse2.MultiplyAddAdjacent(pairs, taps);
            }
            ref short words = ref Unsafe.As<T, short>(ref samples);
            Vector128<short> a = Vector64.LoadUnsafe(ref words, (nuint)column).ToVector128Unsafe();
            Vector128<short> b = Vector64.LoadUnsafe(ref words, (nuint)(column + stride)).ToVector128Unsafe();
            return Sse2.MultiplyAddAdjacent(Sse2.UnpackLow(a, b), taps);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> PairEight<T>(ref T samples, int column, int stride, Vector256<short> taps)
            where T : unmanaged
        {
            if (typeof(T) == typeof(byte))
            {
                Vector128<byte> first = LoadEightBytes(ref samples, column);
                Vector128<byte> second = LoadEightBytes(ref samples, column + stride);
                Vector256<short> pairs = Avx2.ConvertToVector256Int16(Sse2.UnpackLow(first, second));
                return Avx2.MultiplyAddAdjacent(pairs, taps);
            }
            ref short words = ref Unsafe.As<T, short>(ref samples);
            Vector128<short> a = Vector128.LoadUnsafe(ref words, (nuint)column);
            Vector128<short> b = Vector128.LoadUnsafe(ref words, (nuint)(column + stride));
            Vector256<short> interleaved = Vector256.Create(Sse2.UnpackLow(a, b), Sse2.UnpackHigh(a, b));
            return Avx2.MultiplyAddAdjacent(interleaved, taps);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<byte> LoadFourBytes<T>(ref T samples, int column) =>
            Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<uint>(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref samples, column)))).AsByte();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<byte> LoadEightBytes<T>(ref T samples, int column) =>
            Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref samples, column)))).AsByte();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> Clip(Vector128<short> values, Vector128<short> limit) =>
            Sse2.Min(Sse2.Max(values, Vector128<short>.Zero), limit);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreFourX86<T>(ref T destination, int column, Vector128<short> words)
        {
            ref T start = ref Unsafe.Add(ref destination, column);
            if (typeof(T) == typeof(byte))
            {
                uint bytes = Sse2.PackUnsignedSaturate(words, Vector128<short>.Zero).AsUInt32().ToScalar();
                Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref start), bytes);
                return;
            }
            words.GetLower().StoreUnsafe(ref Unsafe.As<T, short>(ref start));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreEightX86<T>(ref T destination, int column, Vector128<short> words)
        {
            ref T start = ref Unsafe.Add(ref destination, column);
            if (typeof(T) == typeof(byte))
            {
                ulong bytes = Sse2.PackUnsignedSaturate(words, Vector128<short>.Zero).AsUInt64().ToScalar();
                Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref start), bytes);
                return;
            }
            words.StoreUnsafe(ref Unsafe.As<T, short>(ref start));
        }
    }
}
