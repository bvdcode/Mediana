// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static class H264FractionalEight
    {
        internal static (int UpperLeft, int Above, int UpperRight, int Left, int Right, int LowerLeft, int Below, int LowerRight)
            Difference(ReadOnlySpan<byte> source, ReadOnlySpan<byte> horizontal, int horizontalStride,
                ReadOnlySpan<byte> vertical, int verticalStride, ReadOnlySpan<byte> center, int centerStride)
        {
            ref byte original = ref MemoryMarshal.GetReference(source);
            ref byte horizontalSamples = ref MemoryMarshal.GetReference(horizontal);
            ref byte verticalSamples = ref MemoryMarshal.GetReference(vertical);
            ref byte centerSamples = ref MemoryMarshal.GetReference(center);
            if (Avx2.IsSupported)
            {
                return DifferenceAvx2(source, ref horizontalSamples, horizontalStride, ref verticalSamples, verticalStride,
                    ref centerSamples, centerStride);
            }
            Vector128<ushort> upperLeft = Vector128<ushort>.Zero;
            Vector128<ushort> above = Vector128<ushort>.Zero;
            Vector128<ushort> upperRight = Vector128<ushort>.Zero;
            Vector128<ushort> left = Vector128<ushort>.Zero;
            Vector128<ushort> right = Vector128<ushort>.Zero;
            Vector128<ushort> lowerLeft = Vector128<ushort>.Zero;
            Vector128<ushort> below = Vector128<ushort>.Zero;
            Vector128<ushort> lowerRight = Vector128<ushort>.Zero;
            Vector128<byte> upperRow = Vector128.LoadUnsafe(ref verticalSamples);
            for (int row = 0; row < 16; row++)
            {
                Vector128<byte> input = Vector128.LoadUnsafe(ref original, (nuint)(row * 16));
                int horizontalOffset = row * horizontalStride;
                Vector128<byte> leftRow = Vector128.LoadUnsafe(ref horizontalSamples, (nuint)horizontalOffset);
                Vector128<byte> rightRow = Vector128.LoadUnsafe(ref horizontalSamples, (nuint)(horizontalOffset + 1));
                Vector128<byte> lowerRow = Vector128.LoadUnsafe(ref verticalSamples, (nuint)((row + 1) * verticalStride));
                Vector128<byte> middle = Vector128.LoadUnsafe(ref centerSamples, (nuint)(row * centerStride));
                upperLeft += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(upperRow, leftRow));
                above += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(upperRow, middle));
                upperRight += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(upperRow, rightRow));
                left += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(leftRow, middle));
                right += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(rightRow, middle));
                lowerLeft += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(lowerRow, leftRow));
                below += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(lowerRow, middle));
                lowerRight += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(lowerRow, rightRow));
                upperRow = lowerRow;
            }
            return (BlockDifference.Total(upperLeft), BlockDifference.Total(above), BlockDifference.Total(upperRight),
                BlockDifference.Total(left), BlockDifference.Total(right), BlockDifference.Total(lowerLeft),
                BlockDifference.Total(below), BlockDifference.Total(lowerRight));
        }

        private static (int UpperLeft, int Above, int UpperRight, int Left, int Right, int LowerLeft, int Below, int LowerRight)
            DifferenceAvx2(ReadOnlySpan<byte> source, ref byte horizontalSamples, int horizontalStride,
                ref byte verticalSamples, int verticalStride, ref byte centerSamples, int centerStride)
        {
            Vector256<ushort> upperLeft = Vector256<ushort>.Zero;
            Vector256<ushort> above = Vector256<ushort>.Zero;
            Vector256<ushort> upperRight = Vector256<ushort>.Zero;
            Vector256<ushort> left = Vector256<ushort>.Zero;
            Vector256<ushort> right = Vector256<ushort>.Zero;
            Vector256<ushort> lowerLeft = Vector256<ushort>.Zero;
            Vector256<ushort> below = Vector256<ushort>.Zero;
            Vector256<ushort> lowerRight = Vector256<ushort>.Zero;
            Vector128<byte> upperRow = Vector128.LoadUnsafe(ref verticalSamples);
            for (int row = 0; row < 16; row += 2)
            {
                Vector256<byte> input = Pair(ref MemoryMarshal.GetReference(source), row * 16);
                int horizontalOffset = row * horizontalStride;
                Vector256<byte> leftRow = Pair(ref horizontalSamples, horizontalOffset);
                Vector256<byte> rightRow = Pair(ref horizontalSamples, horizontalOffset + 1);
                Vector128<byte> lowerRow = Vector128.LoadUnsafe(ref verticalSamples, (nuint)((row + 1) * verticalStride));
                Vector256<byte> lowerRows = Vector256.Create(lowerRow,
                    Vector128.LoadUnsafe(ref verticalSamples, (nuint)((row + 2) * verticalStride)));
                Vector256<byte> upperRows = Vector256.Create(upperRow, lowerRow);
                Vector256<byte> middle = Pair(ref centerSamples, row * centerStride);
                upperLeft += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(upperRows, leftRow));
                above += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(upperRows, middle));
                upperRight += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(upperRows, rightRow));
                left += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(leftRow, middle));
                right += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(rightRow, middle));
                lowerLeft += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(lowerRows, leftRow));
                below += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(lowerRows, middle));
                lowerRight += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(lowerRows, rightRow));
                upperRow = lowerRows.GetUpper();
            }
            return (BlockDifference.Total(upperLeft), BlockDifference.Total(above), BlockDifference.Total(upperRight),
                BlockDifference.Total(left), BlockDifference.Total(right), BlockDifference.Total(lowerLeft),
                BlockDifference.Total(below), BlockDifference.Total(lowerRight));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<byte> Pair(ref byte source, int offset) =>
            Vector256.Create(Vector128.LoadUnsafe(ref source, (nuint)offset),
                Vector128.LoadUnsafe(ref source, (nuint)(offset + 16)));
    }
}
