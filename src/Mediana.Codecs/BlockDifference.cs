// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs
{
    internal static class BlockDifference
    {
        public static int SumPackedMacroblock(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction) =>
            SumPacked(source[..(16 * 16 + 2 * 8 * 8)], prediction);

        public static int SumPackedChroma(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction) =>
            SumPacked(source[..128], prediction);

        private static int SumPacked(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction)
        {
            prediction = prediction[..source.Length];
            if (Avx2.IsSupported)
            {
                return SumPackedAvx2(source, prediction);
            }

            Vector128<ushort> partial = Vector128<ushort>.Zero;
            ref byte left = ref MemoryMarshal.GetReference(source);
            ref byte right = ref MemoryMarshal.GetReference(prediction);
            for (nuint i = 0; i < (nuint)source.Length; i += (nuint)Vector128<byte>.Count)
            {
                partial += Accumulate16(Vector128.LoadUnsafe(ref left, i), Vector128.LoadUnsafe(ref right, i));
            }
            return Sse2.IsSupported
                ? Total(partial)
                : (int)Vector128.Sum(Vector128.WidenLower(partial) + Vector128.WidenUpper(partial));
        }

        private static int SumPackedAvx2(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction)
        {
            Vector256<ushort> partial = Vector256<ushort>.Zero;
            ref byte left = ref MemoryMarshal.GetReference(source);
            ref byte right = ref MemoryMarshal.GetReference(prediction);
            for (nuint i = 0; i < (nuint)source.Length; i += (nuint)Vector256<byte>.Count)
            {
                partial += Avx2.SumAbsoluteDifferences(Vector256.LoadUnsafe(ref left, i),
                    Vector256.LoadUnsafe(ref right, i));
            }
            return Total(partial);
        }

        public static int Sum16x16(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, int stride, int stop)
        {
            if (Avx2.IsSupported)
            {
                return Sum16x16Avx2(source, prediction, stride, stop);
            }

            int sum = 0;
            for (int row = 0; row < 16; row += 4)
            {
                Vector128<ushort> partial = Vector128<ushort>.Zero;
                for (int offset = 0; offset < 4; offset++)
                {
                    Vector128<byte> left = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(source), (nuint)((row + offset) * 16));
                    Vector128<byte> right = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(prediction), (nuint)((row + offset) * stride));
                    partial += Accumulate16(left, right);
                }
                sum += Total(partial);
                if (sum > stop)
                {
                    break;
                }
            }
            return sum;
        }

        private static int Sum16x16Avx2(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, int stride, int stop)
        {
            if (stride == 16)
            {
                return Sum16x16ContiguousAvx2(source, prediction, stop);
            }

            int sum = 0;
            ref byte sourceReference = ref MemoryMarshal.GetReference(source);
            ref byte predictionReference = ref MemoryMarshal.GetReference(prediction);
            for (int row = 0; row < 16; row += 4)
            {
                Vector256<ushort> partial = Vector256<ushort>.Zero;
                for (int offset = 0; offset < 4; offset += 2)
                {
                    int firstRow = row + offset;
                    Vector128<byte> leftFirst = Vector128.LoadUnsafe(ref sourceReference, (nuint)(firstRow * 16));
                    Vector128<byte> leftSecond = Vector128.LoadUnsafe(ref sourceReference, (nuint)((firstRow + 1) * 16));
                    Vector128<byte> rightFirst = Vector128.LoadUnsafe(ref predictionReference, (nuint)(firstRow * stride));
                    Vector128<byte> rightSecond = Vector128.LoadUnsafe(ref predictionReference, (nuint)((firstRow + 1) * stride));
                    partial += Avx2.SumAbsoluteDifferences(Vector256.Create(leftFirst, leftSecond),
                        Vector256.Create(rightFirst, rightSecond));
                }

                sum += Total(partial);
                if (sum > stop)
                {
                    break;
                }
            }

            return sum;
        }

        private static int Sum16x16ContiguousAvx2(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, int stop)
        {
            int sum = 0;
            ref byte sourceReference = ref MemoryMarshal.GetReference(source);
            ref byte predictionReference = ref MemoryMarshal.GetReference(prediction);
            for (int row = 0; row < 16; row += 4)
            {
                Vector256<ushort> partial = Vector256<ushort>.Zero;
                for (int offset = 0; offset < 4; offset += 2)
                {
                    int firstRow = row + offset;
                    Vector256<byte> left = Vector256.LoadUnsafe(ref sourceReference, (nuint)(firstRow * 16));
                    Vector256<byte> right = Vector256.LoadUnsafe(ref predictionReference, (nuint)(firstRow * 16));
                    partial += Avx2.SumAbsoluteDifferences(left, right);
                }

                sum += Total(partial);
                if (sum > stop)
                {
                    break;
                }
            }

            return sum;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int SumSquared16(Vector128<byte> left, Vector128<byte> right)
        {
            Vector128<short> low = Vector128.WidenLower(left).AsInt16() - Vector128.WidenLower(right).AsInt16();
            Vector128<short> high = Vector128.WidenUpper(left).AsInt16() - Vector128.WidenUpper(right).AsInt16();
            if (Sse2.IsSupported)
            {
                return Vector128.Sum(Sse2.MultiplyAddAdjacent(low, low) + Sse2.MultiplyAddAdjacent(high, high));
            }
            Vector128<int> a = Vector128.WidenLower(low);
            Vector128<int> b = Vector128.WidenUpper(low);
            Vector128<int> c = Vector128.WidenLower(high);
            Vector128<int> d = Vector128.WidenUpper(high);
            return Vector128.Sum(a * a + b * b + c * c + d * d);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Sum16(Vector128<byte> left, Vector128<byte> right) => Total(Accumulate16(left, right));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Sum32(Vector256<byte> left, Vector256<byte> right)
        {
            if (Avx2.IsSupported)
            {
                return Total(Avx2.SumAbsoluteDifferences(left, right));
            }
            return Sum16(left.GetLower(), right.GetLower()) + Sum16(left.GetUpper(), right.GetUpper());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<ushort> Accumulate16(Vector128<byte> left, Vector128<byte> right)
        {
            if (Sse2.IsSupported)
            {
                return Sse2.SumAbsoluteDifferences(left, right);
            }
            Vector128<byte> difference = Vector128.Subtract(Vector128.Max(left, right), Vector128.Min(left, right));
            return Vector128.WidenLower(difference) + Vector128.WidenUpper(difference);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Total(Vector128<ushort> sums) => Sse2.IsSupported
            ? sums.GetElement(0) + sums.GetElement(4) : Vector128.Sum(sums);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Total(Vector256<ushort> sums) =>
            sums.GetElement(0) + sums.GetElement(4) + sums.GetElement(8) + sums.GetElement(12);
    }
}
