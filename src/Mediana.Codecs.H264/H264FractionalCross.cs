// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static class H264FractionalCross
    {
        private const int Block = 16;

        internal static (int Left, int Right, int Above, int Below) Difference(ReadOnlySpan<byte> source,
            ReadOnlySpan<byte> horizontal, int horizontalStride, ReadOnlySpan<byte> vertical, int verticalStride,
            ReadOnlySpan<byte> center, int centerStride, int cutoff)
        {
            ref byte original = ref MemoryMarshal.GetReference(source);
            ref byte horizontalSamples = ref MemoryMarshal.GetReference(horizontal);
            ref byte verticalSamples = ref MemoryMarshal.GetReference(vertical);
            ref byte centerSamples = ref MemoryMarshal.GetReference(center);
            bool averaged = !center.IsEmpty;
            if (Avx2.IsSupported)
            {
                return DifferenceAvx2(source, ref horizontalSamples, horizontalStride, ref verticalSamples, verticalStride,
                    ref centerSamples, centerStride, averaged, cutoff);
            }
            Vector128<ushort> left = Vector128<ushort>.Zero;
            Vector128<ushort> right = Vector128<ushort>.Zero;
            Vector128<ushort> above = Vector128<ushort>.Zero;
            Vector128<ushort> below = Vector128<ushort>.Zero;
            Vector128<byte> upperRow = Vector128.LoadUnsafe(ref verticalSamples);
            for (int group = 0; group < Block; group += 4)
            {
                for (int row = group; row < group + 4; row++)
                {
                    Vector128<byte> input = Vector128.LoadUnsafe(ref original, (nuint)(row * Block));
                    int horizontalOffset = row * horizontalStride;
                    Vector128<byte> leftRow = Vector128.LoadUnsafe(ref horizontalSamples, (nuint)horizontalOffset);
                    Vector128<byte> rightRow = Vector128.LoadUnsafe(ref horizontalSamples, (nuint)(horizontalOffset + 1));
                    Vector128<byte> lowerRow = Vector128.LoadUnsafe(ref verticalSamples, (nuint)((row + 1) * verticalStride));
                    if (averaged)
                    {
                        Vector128<byte> middle = Vector128.LoadUnsafe(ref centerSamples, (nuint)(row * centerStride));
                        leftRow = H264SampleAverage.Rounded(leftRow, middle);
                        rightRow = H264SampleAverage.Rounded(rightRow, middle);
                        left += BlockDifference.Accumulate16(input, leftRow);
                        right += BlockDifference.Accumulate16(input, rightRow);
                        above += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(upperRow, middle));
                        below += BlockDifference.Accumulate16(input, H264SampleAverage.Rounded(lowerRow, middle));
                    }
                    else
                    {
                        left += BlockDifference.Accumulate16(input, leftRow);
                        right += BlockDifference.Accumulate16(input, rightRow);
                        above += BlockDifference.Accumulate16(input, upperRow);
                        below += BlockDifference.Accumulate16(input, lowerRow);
                    }
                    upperRow = lowerRow;
                }

                if (BlockDifference.Total(left) > cutoff && BlockDifference.Total(right) > cutoff &&
                    BlockDifference.Total(above) > cutoff && BlockDifference.Total(below) > cutoff)
                {
                    break;
                }
            }
            return (BlockDifference.Total(left), BlockDifference.Total(right),
                BlockDifference.Total(above), BlockDifference.Total(below));
        }

        private static (int Left, int Right, int Above, int Below) DifferenceAvx2(ReadOnlySpan<byte> source,
            ref byte horizontalSamples, int horizontalStride, ref byte verticalSamples, int verticalStride,
            ref byte centerSamples, int centerStride, bool averaged, int cutoff)
        {
            Vector256<ushort> left = Vector256<ushort>.Zero;
            Vector256<ushort> right = Vector256<ushort>.Zero;
            Vector256<ushort> above = Vector256<ushort>.Zero;
            Vector256<ushort> below = Vector256<ushort>.Zero;
            Vector128<byte> upperRow = Vector128.LoadUnsafe(ref verticalSamples);
            for (int row = 0; row < Block; row += 2)
            {
                Vector256<byte> input = Pair(ref MemoryMarshal.GetReference(source), row * Block);
                int horizontalOffset = row * horizontalStride;
                Vector256<byte> leftRow = Pair(ref horizontalSamples, horizontalOffset);
                Vector256<byte> rightRow = Pair(ref horizontalSamples, horizontalOffset + 1);
                Vector128<byte> lowerRow = Vector128.LoadUnsafe(ref verticalSamples, (nuint)((row + 1) * verticalStride));
                Vector256<byte> lowerRows = Vector256.Create(lowerRow,
                    Vector128.LoadUnsafe(ref verticalSamples, (nuint)((row + 2) * verticalStride)));
                Vector256<byte> upperRows = Vector256.Create(upperRow, lowerRow);
                if (averaged)
                {
                    Vector256<byte> middle = Pair(ref centerSamples, row * centerStride);
                    left += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(leftRow, middle));
                    right += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(rightRow, middle));
                    above += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(upperRows, middle));
                    below += BlockDifference.Accumulate32(input, H264SampleAverage.Rounded(lowerRows, middle));
                }
                else
                {
                    left += BlockDifference.Accumulate32(input, leftRow);
                    right += BlockDifference.Accumulate32(input, rightRow);
                    above += BlockDifference.Accumulate32(input, upperRows);
                    below += BlockDifference.Accumulate32(input, lowerRows);
                }
                upperRow = lowerRows.GetUpper();
                if ((row & 3) == 2 && BlockDifference.Total(left) > cutoff && BlockDifference.Total(right) > cutoff
                    && BlockDifference.Total(above) > cutoff && BlockDifference.Total(below) > cutoff)
                {
                    break;
                }
            }
            return (BlockDifference.Total(left), BlockDifference.Total(right),
                BlockDifference.Total(above), BlockDifference.Total(below));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<byte> Pair(ref byte source, int offset) =>
            Vector256.Create(Vector128.LoadUnsafe(ref source, (nuint)offset),
                Vector128.LoadUnsafe(ref source, (nuint)(offset + Block)));
    }
}
