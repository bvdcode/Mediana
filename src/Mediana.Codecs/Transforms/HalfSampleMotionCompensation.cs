// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Transforms
{
    internal static class HalfSampleMotionCompensation
    {
        internal static void Predict(Span<byte> target, ReadOnlySpan<byte> reference, int stride,
            int blockWidth, int blockHeight, int halfX, int halfY, int roundingBias, bool average)
        {
            int shift = halfX + halfY;
            int bias = shift == 2 ? roundingBias + 1 : roundingBias;
            int sourceWidth = blockWidth + halfX;
            for (int row = 0; row < blockHeight; row++)
            {
                int offset = row * stride;
                ReadOnlySpan<byte> top = reference.Slice(offset, sourceWidth);
                Span<byte> output = target.Slice(offset, blockWidth);
                if (shift == 0 && !average)
                {
                    top.CopyTo(output);
                    continue;
                }
                ReadOnlySpan<byte> bottom = reference.Slice(offset + halfY * stride, sourceWidth);
                int column = 0;
                if (Vector128.IsHardwareAccelerated)
                {
                    Vector128<ushort> filterBias = Vector128.Create((ushort)bias);
                    Vector128<ushort> blendBias = Vector128.Create((ushort)1);
                    for (; column + 8 <= blockWidth; column += 8)
                    {
                        Vector128<ushort> value = Load8(top, column);
                        if (halfX != 0) { value += Load8(top, column + 1); }
                        if (halfY != 0)
                        {
                            value += Load8(bottom, column);
                            if (halfX != 0) { value += Load8(bottom, column + 1); }
                        }
                        if (shift != 0) { value = (value + filterBias) >> shift; }
                        if (average) { value = (value + Load8(output, column) + blendBias) >> 1; }
                        Vector128.Narrow(value, Vector128<ushort>.Zero).GetLower()
                            .StoreUnsafe(ref MemoryMarshal.GetReference(output), (nuint)column);
                    }
                }
                for (; column < blockWidth; column++)
                {
                    int value = top[column];
                    if (halfX != 0) { value += top[column + 1]; }
                    if (halfY != 0)
                    {
                        value += bottom[column];
                        if (halfX != 0) { value += bottom[column + 1]; }
                    }
                    if (shift != 0) { value = (value + bias) >> shift; }
                    output[column] = (byte)(average ? (output[column] + value + 1) >> 1 : value);
                }
            }
        }

        private static Vector128<ushort> Load8(ReadOnlySpan<byte> row, int column) =>
            Vector128.WidenLower(Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(row), (nuint)column).ToVector128());
    }
}
