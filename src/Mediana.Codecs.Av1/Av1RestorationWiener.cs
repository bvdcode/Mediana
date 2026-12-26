// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Av1
{
    internal static class Av1RestorationWiener
    {
        internal static void Filter<T>(Av1RestorationSource<T> source, Span<T> output, int stride, int x, int y, int width, int height, Av1RestorationUnit unit, int bitDepth = 8) where T : unmanaged, IBinaryInteger<T>
        {
            Av1WienerParameters parameters = new(unit, bitDepth);
            Span<int> intermediate = stackalloc int[(height + 6) * width];
            Span<int> window = stackalloc int[width + 6];
            for (int row = 0; row < height + 6; row++)
            {
                ExtendRow(source.Row(y + row - 3), x - 3, window);
                Span<int> line = intermediate.Slice(row * width, width);
                FilterHorizontal(window, line, unit, parameters);
            }
            if (typeof(T) == typeof(ushort) && Vector128.IsHardwareAccelerated)
            {
                FilterVerticalU16(intermediate, MemoryMarshal.Cast<T, ushort>(output), stride, x, y, width, height,
                    unit, parameters);
                return;
            }
            for (int row = 0; row < height; row++)
            {
                Av1WienerVerticalRows rows = new(intermediate, row, width);
                Span<T> line = output.Slice((y + row) * stride + x, width);
                for (int column = 0; column < width; column++)
                {
                    int sum = rows.Sum(column, unit, parameters.CenterY);
                    int value = Math.Clamp((sum + parameters.SecondBias) >> parameters.SecondRound,
                        0, parameters.Maximum);
                    line[column] = T.CreateTruncating(value);
                }
            }
        }

        private static void FilterHorizontal(ReadOnlySpan<int> window, Span<int> output, Av1RestorationUnit unit,
            Av1WienerParameters parameters)
        {
            int column = 0;
            if (Vector128.IsHardwareAccelerated)
            {
                ref int source = ref MemoryMarshal.GetReference(window);
                ref int destination = ref MemoryMarshal.GetReference(output);
                Vector128<int> h0 = Vector128.Create((int)unit.H0);
                Vector128<int> h1 = Vector128.Create((int)unit.H1);
                Vector128<int> h2 = Vector128.Create((int)unit.H2);
                Vector128<int> centerVector = Vector128.Create(parameters.CenterX);
                Vector128<int> biasVector = Vector128.Create(parameters.FirstBias);
                Vector128<int> minimum = Vector128.Create(-parameters.Offset);
                Vector128<int> maximum = Vector128.Create(parameters.Limit);
                for (; column <= output.Length - Vector128<int>.Count; column += Vector128<int>.Count)
                {
                    Vector128<int> sum =
                        (Vector128.LoadUnsafe(ref source, (nuint)column) + Vector128.LoadUnsafe(ref source, (nuint)(column + 6))) * h0 +
                        (Vector128.LoadUnsafe(ref source, (nuint)(column + 1)) + Vector128.LoadUnsafe(ref source, (nuint)(column + 5))) * h1 +
                        (Vector128.LoadUnsafe(ref source, (nuint)(column + 2)) + Vector128.LoadUnsafe(ref source, (nuint)(column + 4))) * h2 +
                        Vector128.LoadUnsafe(ref source, (nuint)(column + 3)) * centerVector;
                    Vector128<int> value = Vector128.ShiftRightArithmetic(sum + biasVector, parameters.FirstRound);
                    Vector128.Min(Vector128.Max(value, minimum), maximum).StoreUnsafe(ref destination, (nuint)column);
                }
            }
            for (; column < output.Length; column++)
            {
                int sum = (window[column] + window[column + 6]) * unit.H0
                    + (window[column + 1] + window[column + 5]) * unit.H1
                    + (window[column + 2] + window[column + 4]) * unit.H2
                    + window[column + 3] * parameters.CenterX;
                output[column] = Math.Clamp((sum + parameters.FirstBias) >> parameters.FirstRound,
                    -parameters.Offset, parameters.Limit);
            }
        }

        private static void FilterVerticalU16(ReadOnlySpan<int> intermediate, Span<ushort> output, int stride,
            int x, int y, int width, int height, Av1RestorationUnit unit, Av1WienerParameters parameters)
        {
            Vector128<int> v0 = Vector128.Create((int)unit.V0);
            Vector128<int> v1 = Vector128.Create((int)unit.V1);
            Vector128<int> v2 = Vector128.Create((int)unit.V2);
            Vector128<int> centerVector = Vector128.Create(parameters.CenterY);
            Vector128<int> biasVector = Vector128.Create(parameters.SecondBias);
            Vector128<int> minimum = Vector128<int>.Zero;
            Vector128<int> maximumVector = Vector128.Create(parameters.Maximum);
            for (int row = 0; row < height; row++)
            {
                Av1WienerVerticalRows rows = new(intermediate, row, width);
                Span<ushort> line = output.Slice((y + row) * stride + x, width);
                ref ushort destination = ref MemoryMarshal.GetReference(line);
                int column = 0;
                for (; column <= width - 8; column += 8)
                {
                    Vector128<int> lower = VerticalSum(rows, column, v0, v1, v2, centerVector, biasVector,
                        parameters.SecondRound, minimum, maximumVector);
                    Vector128<int> upper = VerticalSum(rows, column + 4, v0, v1, v2, centerVector, biasVector,
                        parameters.SecondRound, minimum, maximumVector);
                    Vector128<short> packed = Vector128.NarrowWithSaturation(lower, upper);
                    packed.AsUInt16().StoreUnsafe(ref destination, (nuint)column);
                }
                for (; column < width; column++)
                {
                    int sum = rows.Sum(column, unit, parameters.CenterY);
                    line[column] = (ushort)Math.Clamp((sum + parameters.SecondBias) >> parameters.SecondRound,
                        0, parameters.Maximum);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> VerticalSum(Av1WienerVerticalRows rows, int column,
            Vector128<int> v0, Vector128<int> v1, Vector128<int> v2,
            Vector128<int> centerVector, Vector128<int> bias, int shift, Vector128<int> minimum, Vector128<int> maximum)
        {
            Vector128<int> sum =
                (Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(rows.First), (nuint)column) +
                    Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(rows.Seventh), (nuint)column)) * v0 +
                (Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(rows.Second), (nuint)column) +
                    Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(rows.Sixth), (nuint)column)) * v1 +
                (Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(rows.Third), (nuint)column) +
                    Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(rows.Fifth), (nuint)column)) * v2 +
                Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(rows.Center), (nuint)column) * centerVector;
            Vector128<int> value = Vector128.ShiftRightArithmetic(sum + bias, shift);
            return Vector128.Min(Vector128.Max(value, minimum), maximum);
        }

        private static void ExtendRow<T>(ReadOnlySpan<T> source, int start, Span<int> window)
            where T : unmanaged, IBinaryInteger<T>
        {
            int left = Math.Max(-start, 0);
            int sourceStart = Math.Max(start, 0);
            int count = Math.Min(source.Length - sourceStart, window.Length - left);
            window[..left].Fill(int.CreateTruncating(source[0]));
            ReadOnlySpan<T> samples = source.Slice(sourceStart, count);
            for (int index = 0; index < samples.Length; index++)
            {
                window[left + index] = int.CreateTruncating(samples[index]);
            }
            window[(left + count)..].Fill(int.CreateTruncating(source[^1]));
        }
    }
}
