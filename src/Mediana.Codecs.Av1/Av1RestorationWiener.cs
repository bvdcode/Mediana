// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal static class Av1RestorationWiener
    {
        internal static void Filter<T>(Av1RestorationSource<T> source, Span<T> output, int stride, int x, int y, int width, int height, Av1RestorationUnit unit, int bitDepth = 8) where T : unmanaged, IBinaryInteger<T>
        {
            int firstRound = bitDepth switch
            {
                8 or 10 => 3,
                12 => 5,
                _ => throw new ArgumentOutOfRangeException(nameof(bitDepth))
            };
            int secondRound = 14 - firstRound;
            int firstBias = 1 << (firstRound - 1);
            int secondBias = 1 << (secondRound - 1);
            int offset = 1 << (bitDepth + 6 - firstRound);
            int limit = (1 << (bitDepth + 8 - firstRound)) - 1 - offset;
            int maximum = (1 << bitDepth) - 1;
            int centerX = 128 - 2 * (unit.H0 + unit.H1 + unit.H2);
            int centerY = 128 - 2 * (unit.V0 + unit.V1 + unit.V2);
            Span<int> intermediate = stackalloc int[(height + 6) * width];
            Span<int> window = stackalloc int[width + 6];
            for (int row = 0; row < height + 6; row++)
            {
                ExtendRow(source.Row(y + row - 3), x - 3, window);
                Span<int> line = intermediate.Slice(row * width, width);
                for (int column = 0; column < width; column++)
                {
                    int sum = (window[column] + window[column + 6]) * unit.H0
                        + (window[column + 1] + window[column + 5]) * unit.H1
                        + (window[column + 2] + window[column + 4]) * unit.H2
                        + window[column + 3] * centerX;
                    line[column] = Math.Clamp((sum + firstBias) >> firstRound, -offset, limit);
                }
            }
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<int> first = intermediate.Slice(row * width, width);
                ReadOnlySpan<int> second = intermediate.Slice((row + 1) * width, width);
                ReadOnlySpan<int> third = intermediate.Slice((row + 2) * width, width);
                ReadOnlySpan<int> center = intermediate.Slice((row + 3) * width, width);
                ReadOnlySpan<int> fifth = intermediate.Slice((row + 4) * width, width);
                ReadOnlySpan<int> sixth = intermediate.Slice((row + 5) * width, width);
                ReadOnlySpan<int> seventh = intermediate.Slice((row + 6) * width, width);
                Span<T> line = output.Slice((y + row) * stride + x, width);
                for (int column = 0; column < width; column++)
                {
                    int sum = (first[column] + seventh[column]) * unit.V0
                        + (second[column] + sixth[column]) * unit.V1
                        + (third[column] + fifth[column]) * unit.V2
                        + center[column] * centerY;
                    line[column] = T.CreateTruncating(Math.Clamp((sum + secondBias) >> secondRound, 0, maximum));
                }
            }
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
