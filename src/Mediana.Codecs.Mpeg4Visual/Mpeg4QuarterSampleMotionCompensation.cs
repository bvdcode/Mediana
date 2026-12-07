// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Mpeg4Visual
{
    internal static class Mpeg4QuarterSampleMotionCompensation
    {
        private const int TapCount = 8;
        private const int ReflectedSamples = 3;
        private const int MaximumBlockSize = 16;
        private const int FilterShift = 5;
        private const int CenterWeight = 20;
        private const int InnerWeight = 6;
        private const int MiddleWeight = 3;

        internal static void Predict(Span<byte> target, ReadOnlySpan<byte> reference, int stride, int height,
            int x, int y, int size, int motionX, int motionY, bool noRounding, bool average)
        {
            int fractionX = motionX & 3;
            int fractionY = motionY & 3;
            int integerX = motionX >> 2;
            int integerY = motionY >> 2;
            if ((fractionX | fractionY) == 0)
            {
                Mpeg4MotionCompensation.PredictHalf(target, reference, stride, height, x, y,
                    size, size, integerX * 2, integerY * 2, noRounding, average);
                return;
            }

            int round = noRounding ? 0 : 1;
            int rowCount = size + 1;
            int rowsToRead = fractionY == 0 ? size : rowCount;
            Span<byte> horizontal = stackalloc byte[MaximumBlockSize * (MaximumBlockSize + 1)];
            Span<byte> rowWindow = stackalloc byte[MaximumBlockSize + TapCount - 1];
            Span<int> offsets = stackalloc int[TapCount];
            for (int tap = 0; tap < TapCount; tap++) { offsets[tap] = tap; }

            int adjacentX = (fractionX & 1) == 0 ? -1 : ReflectedSamples + (fractionX >> 1);
            for (int row = 0; row < rowsToRead; row++)
            {
                int sourceY = Math.Clamp(y + integerY + row, 0, height - 1);
                ReadOnlySpan<byte> source = reference.Slice(sourceY * stride, stride);
                Span<byte> output = horizontal.Slice(row * size, size);
                if (fractionX == 0)
                {
                    CopyClamped(source, x + integerX, output);
                    continue;
                }

                Span<byte> samples = rowWindow.Slice(ReflectedSamples, size + 1);
                CopyClamped(source, x + integerX, samples);
                for (int i = 0; i < ReflectedSamples; i++)
                {
                    rowWindow[ReflectedSamples - 1 - i] = samples[i];
                    rowWindow[ReflectedSamples + size + 1 + i] = samples[size - i];
                }
                FilterRow(output, rowWindow, offsets, adjacentX, round, average: false);
            }

            for (int row = 0; row < size; row++)
            {
                Span<byte> output = target.Slice((y + row) * stride + x, size);
                if (fractionY == 0)
                {
                    CopyResult(horizontal.Slice(row * size, size), output, average);
                    continue;
                }

                for (int tap = 0; tap < TapCount; tap++)
                {
                    offsets[tap] = Mirror(row + tap - ReflectedSamples, rowCount) * size;
                }
                int adjacentY = (fractionY & 1) == 0 ? -1 : (row + (fractionY >> 1)) * size;
                FilterRow(output, horizontal, offsets, adjacentY, round, average);
            }
        }

        private static void CopyClamped(ReadOnlySpan<byte> source, int start, Span<byte> output)
        {
            if (start >= 0 && start <= source.Length - output.Length)
            {
                source.Slice(start, output.Length).CopyTo(output);
                return;
            }
            for (int i = 0; i < output.Length; i++)
            {
                output[i] = source[Math.Clamp(start + i, 0, source.Length - 1)];
            }
        }

        private static void CopyResult(ReadOnlySpan<byte> source, Span<byte> output, bool average)
        {
            if (!average)
            {
                source.CopyTo(output);
                return;
            }
            for (int i = 0; i < output.Length; i++)
            {
                output[i] = (byte)((output[i] + source[i] + 1) >> 1);
            }
        }

        private static int Mirror(int index, int length)
        {
            if (index < 0) { return -index - 1; }
            if (index >= length) { return 2 * length - index - 1; }
            return index;
        }

        private static void FilterRow(Span<byte> output, ReadOnlySpan<byte> source, ReadOnlySpan<int> offsets,
            int adjacent, int round, bool average)
        {
            const int HalfSampleBias = (1 << (FilterShift - 1)) - 1;
            int bias = HalfSampleBias + round;
            int column = 0;
            if (Vector128.IsHardwareAccelerated)
            {
                Vector128<short> filterBias = Vector128.Create((short)bias);
                Vector128<short> blendBias = Vector128.Create((short)round);
                Vector128<short> maximum = Vector128.Create((short)255);
                for (; column + Vector64<byte>.Count <= output.Length; column += Vector64<byte>.Count)
                {
                    Vector128<short> outer = Load8(source, offsets[0] + column) + Load8(source, offsets[7] + column);
                    Vector128<short> middle = Load8(source, offsets[1] + column) + Load8(source, offsets[6] + column);
                    Vector128<short> inner = Load8(source, offsets[2] + column) + Load8(source, offsets[5] + column);
                    Vector128<short> center = Load8(source, offsets[3] + column) + Load8(source, offsets[4] + column);
                    Vector128<short> value = (center * CenterWeight + middle * MiddleWeight - inner * InnerWeight - outer + filterBias) >> FilterShift;
                    value = Vector128.Min(Vector128.Max(value, Vector128<short>.Zero), maximum);
                    if (adjacent >= 0) { value = (value + Load8(source, adjacent + column) + blendBias) >> 1; }
                    if (average) { value = (value + Load8(output, column) + Vector128<short>.One) >> 1; }
                    Vector128.Narrow(value.AsUInt16(), Vector128<ushort>.Zero).GetLower()
                        .StoreUnsafe(ref MemoryMarshal.GetReference(output), (nuint)column);
                }
            }

            for (; column < output.Length; column++)
            {
                int outer = source[offsets[0] + column] + source[offsets[7] + column];
                int middle = source[offsets[1] + column] + source[offsets[6] + column];
                int inner = source[offsets[2] + column] + source[offsets[5] + column];
                int center = source[offsets[3] + column] + source[offsets[4] + column];
                int value = Math.Clamp((center * CenterWeight + middle * MiddleWeight - inner * InnerWeight - outer + bias) >> FilterShift, 0, 255);
                if (adjacent >= 0) { value = (value + source[adjacent + column] + round) >> 1; }
                output[column] = (byte)(average ? (output[column] + value + 1) >> 1 : value);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> Load8(ReadOnlySpan<byte> source, int offset) =>
            Vector128.WidenLower(Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(source), (nuint)offset).ToVector128Unsafe()).AsInt16();
    }
}
