// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264HighPrecisionInterpolationTests
    {
        [Theory]
        [InlineData(9, 4, 4)]
        [InlineData(10, 7, 3)]
        [InlineData(10, 12, 5)]
        [InlineData(12, 20, 9)]
        [InlineData(14, 17, 7)]
        [InlineData(9, 8, 4)]
        [InlineData(10, 16, 16)]
        [InlineData(12, 24, 8)]
        [InlineData(14, 16, 12)]
        public void AllLumaAndChromaFractionsMatchSingleSamplePredictions(int depth, int width, int height)
        {
            const int columns = 32;
            const int stride = 35;
            const int rows = 24;
            int maximum = (1 << depth) - 1;
            ushort[] input = new ushort[stride * (rows - 1) + columns];
            Random random = new(9729);
            for (int index = 0; index < input.Length; index++)
            {
                input[index] = (ushort)((index % 3) switch
                {
                    0 => 0,
                    1 => maximum,
                    _ => random.Next(maximum + 1)
                });
            }
            ushort[] actual = new ushort[width * height];
            ushort[] expected = new ushort[actual.Length];
            foreach ((int x, int y) in new[] { (-3, -2), (3, 4), (columns - width - 3, rows - height - 3), (24, 19) })
            {
                for (int dy = 0; dy < 8; dy++)
                {
                    for (int dx = 0; dx < 8; dx++)
                    {
                        if (dx < 4 && dy < 4)
                        {
                            H264HighPrecisionInterpolation.Luma(input, stride, columns, rows, x, y, dx, dy, width, height, actual, maximum);
                            for (int i = 0; i < expected.Length; i++)
                            {
                                H264HighPrecisionInterpolation.Luma(input, stride, columns, rows, x + i % width, y + i / width,
                                    dx, dy, 1, 1, expected.AsSpan(i, 1), maximum);
                            }
                            Assert.Equal(expected, actual);
                        }

                        H264HighPrecisionInterpolation.Chroma(input, stride, columns, rows, x, y, dx, dy, width, height, actual);
                        for (int i = 0; i < expected.Length; i++)
                        {
                            H264HighPrecisionInterpolation.Chroma(input, stride, columns, rows, x + i % width, y + i / width,
                                dx, dy, 1, 1, expected.AsSpan(i, 1));
                        }
                        Assert.Equal(expected, actual);
                    }
                }
            }
        }
    }
}
