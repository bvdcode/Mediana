// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Codecs.Transforms;

namespace Mediana.Codecs.Mpeg4Visual
{
    internal static class Mpeg4MotionCompensation
    {
        internal static void PredictTranslation(Span<byte> target, ReadOnlySpan<byte> reference, int stride, int height,
            int x, int y, int blockSize, int sourceX, int sourceY, int fractionBits, bool noRounding)
        {
            int scale = 1 << fractionBits;
            int mask = scale - 1;
            if (((sourceX | sourceY) & (mask >> 1)) == 0)
            {
                int halfShift = fractionBits - 1;
                PredictHalf(target, reference, stride, height, x, y, blockSize, blockSize,
                    (sourceX >> halfShift) - 2 * x, (sourceY >> halfShift) - 2 * y, noRounding, average: false);
                return;
            }

            int integerX = sourceX >> fractionBits, integerY = sourceY >> fractionBits;
            int rightWeight = sourceX & mask, bottomWeight = sourceY & mask;
            int leftWeight = scale - rightWeight, topWeight = scale - bottomWeight;
            int bias = scale * scale / 2 - (noRounding ? 1 : 0);
            int shift = fractionBits * 2;
            int vectorWidth = Vector64<byte>.Count;
            int sourceWidth = blockSize + (rightWeight == 0 ? 0 : 1);
            if (Vector128.IsHardwareAccelerated && blockSize % vectorWidth == 0 &&
                integerX >= 0 && integerX <= stride - sourceWidth)
            {
                Vector128<ushort> left = Vector128.Create((ushort)leftWeight);
                Vector128<ushort> right = Vector128.Create((ushort)rightWeight);
                Vector128<ushort> topWeightVector = Vector128.Create((ushort)topWeight);
                Vector128<ushort> bottomWeightVector = Vector128.Create((ushort)bottomWeight);
                Vector128<ushort> biasVector = Vector128.Create((ushort)bias);
                bool useRight = rightWeight != 0;
                for (int column = 0; column < blockSize; column += vectorWidth)
                {
                    int referenceX = integerX + column;
                    int targetStart = y * stride + x + column;
                    int top = Math.Clamp(integerY, 0, height - 1) * stride;
                    Vector128<ushort> upper = Horizontal(reference, top + referenceX, left, right, useRight);
                    for (int row = 0; row < blockSize; row++)
                    {
                        int bottom = Math.Clamp(integerY + row + 1, 0, height - 1) * stride;
                        Vector128<ushort> lower = Horizontal(reference, bottom + referenceX, left, right, useRight);
                        Vector128<ushort> value = (upper * topWeightVector + lower * bottomWeightVector + biasVector) >> shift;
                        Vector128.Narrow(value, Vector128<ushort>.Zero).GetLower()
                            .StoreUnsafe(ref MemoryMarshal.GetReference(target), (nuint)(targetStart + row * stride));
                        upper = lower;
                    }
                }
                return;
            }

            for (int row = 0; row < blockSize; row++)
            {
                int top = Math.Clamp(integerY + row, 0, height - 1) * stride;
                int bottom = Math.Clamp(integerY + row + 1, 0, height - 1) * stride;
                Span<byte> output = target.Slice((y + row) * stride + x, blockSize);
                for (int column = 0; column < blockSize; column++)
                {
                    int left = Math.Clamp(integerX + column, 0, stride - 1);
                    int right = Math.Clamp(integerX + column + 1, 0, stride - 1);
                    int upper = reference[top + left] * leftWeight + reference[top + right] * rightWeight;
                    int lower = reference[bottom + left] * leftWeight + reference[bottom + right] * rightWeight;
                    output[column] = (byte)((upper * topWeight + lower * bottomWeight + bias) >> shift);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<ushort> Horizontal(ReadOnlySpan<byte> source, int offset,
            Vector128<ushort> leftWeight, Vector128<ushort> rightWeight, bool useRight)
        {
            Vector128<ushort> result = Load8(source, offset) * leftWeight;
            return useRight ? result + Load8(source, offset + 1) * rightWeight : result;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<ushort> Load8(ReadOnlySpan<byte> source, int offset) =>
            Vector128.WidenLower(Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(source), (nuint)offset).ToVector128Unsafe());

        internal static void PredictHalf(Span<byte> target, ReadOnlySpan<byte> reference, int width, int height,
            int x, int y, int blockWidth, int blockHeight, int mx, int my, bool rounding, bool average)
        {
            int dx = mx >> 1, dy = my >> 1, fx = mx & 1, fy = my & 1, round = rounding ? 0 : 1;
            bool interior = x + dx >= 0 && y + dy >= 0 && x + dx + blockWidth + fx <= width && y + dy + blockHeight + fy <= height;
            if (interior)
            {
                HalfSampleMotionCompensation.Predict(target[(y * width + x)..],
                    reference[((y + dy) * width + x + dx)..], width, blockWidth, blockHeight, fx, fy, round, average);
                return;
            }
            for (int row = 0; row < blockHeight; row++)
            {
                int ry = Math.Clamp(y + dy + row, 0, height - 1), ry1 = Math.Clamp(y + dy + row + fy, 0, height - 1);
                for (int column = 0; column < blockWidth; column++)
                {
                    int rx = Math.Clamp(x + dx + column, 0, width - 1), rx1 = Math.Clamp(x + dx + column + fx, 0, width - 1);
                    int value;
                    if (fx == 0 && fy == 0) { value = reference[ry * width + rx]; }
                    else if (fy == 0) { value = (reference[ry * width + rx] + reference[ry * width + rx1] + round) >> 1; }
                    else if (fx == 0) { value = (reference[ry * width + rx] + reference[ry1 * width + rx] + round) >> 1; }
                    else { value = (reference[ry * width + rx] + reference[ry * width + rx1] + reference[ry1 * width + rx] + reference[ry1 * width + rx1] + round + 1) >> 2; }
                    int at = (y + row) * width + x + column;
                    target[at] = (byte)(average ? (target[at] + value + 1) >> 1 : value);
                }
            }
        }
    }
}
