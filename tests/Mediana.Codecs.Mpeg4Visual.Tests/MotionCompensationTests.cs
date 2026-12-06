// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Mpeg4Visual.Tests
{
    public class MotionCompensationTests
    {
        [Theory]
        [InlineData(8)]
        [InlineData(16)]
        public void EveryHalfPixelRoundingAndCompoundModeMatchesTheSampleFormulaAtEdgesAndInside(int size)
        {
            const int width = 48, height = 48;
            Random random = new(8129);
            byte[] reference = new byte[width * height], initial = new byte[width * height];
            random.NextBytes(reference); random.NextBytes(initial);
            foreach (int position in new[] { 0, 16, 32 })
            {
                for (int my = -5; my <= 5; my++)
                {
                    for (int mx = -5; mx <= 5; mx++)
                    {
                        foreach (bool rounding in new[] { false, true })
                        {
                            foreach (bool average in new[] { false, true })
                            {
                                byte[] actual = initial.ToArray(), expected = initial.ToArray();
                                Mpeg4MotionCompensation.PredictHalf(actual, reference, width, height, position, position, size, size, mx, my, rounding, average);
                                for (int y = 0; y < size; y++)
                                {
                                    for (int x = 0; x < size; x++)
                                    {
                                        int sum = 0, count = 0;
                                        for (int vertical = 0; vertical <= (my & 1); vertical++)
                                        {
                                            for (int horizontal = 0; horizontal <= (mx & 1); horizontal++)
                                            {
                                                int rx = Math.Clamp(position + x + (mx >> 1) + horizontal, 0, width - 1);
                                                int ry = Math.Clamp(position + y + (my >> 1) + vertical, 0, height - 1);
                                                sum += reference[ry * width + rx]; count++;
                                            }
                                        }
                                        int value = (sum + count / 2 - (rounding && count > 1 ? 1 : 0)) / count;
                                        int at = (position + y) * width + position + x;
                                        expected[at] = (byte)(average ? (initial[at] + value + 1) / 2 : value);
                                    }
                                }
                                Assert.Equal(expected, actual);
                            }
                        }
                    }
                }
            }
        }

        [Theory]
        [InlineData(8)]
        [InlineData(16)]
        public void QuarterSampleFilterMatchesScalarFormulaAtImageAndBlockEdges(int size)
        {
            const int width = 48, height = 39;
            Random random = new(1462);
            byte[] reference = new byte[width * height], initial = new byte[width * height];
            byte[] actual = new byte[initial.Length], expected = new byte[initial.Length];
            random.NextBytes(reference); random.NextBytes(initial);
            (int X, int Y)[] positions = [(0, 0), (1, height - size), (width - size, 2), (15, 11), (width - size, height - size)];
            bool[] roundingModes = [false, true];
            foreach ((int x, int y) in positions)
            {
                for (int motionY = -5; motionY <= 6; motionY++)
                {
                    for (int motionX = -5; motionX <= 6; motionX++)
                    {
                        foreach (bool noRounding in roundingModes)
                        {
                            foreach (bool average in roundingModes)
                            {
                                initial.CopyTo(actual, 0);
                                initial.CopyTo(expected, 0);
                                ReferenceQuarterBlock(expected, reference, width, height, x, y, size, motionX, motionY, noRounding, average);
                                Mpeg4QuarterSampleMotionCompensation.Predict(actual, reference, width, height,
                                    x, y, size, motionX, motionY, noRounding, average);
                                Assert.Equal(expected, actual);
                            }
                        }
                    }
                }
            }
        }

        private static void ReferenceQuarterBlock(Span<byte> output, ReadOnlySpan<byte> reference, int width, int height,
            int x, int y, int size, int motionX, int motionY, bool noRounding, bool average)
        {
            int phaseX = motionX & 3, phaseY = motionY & 3;
            int sourceX = x + (motionX >> 2), sourceY = y + (motionY >> 2);
            Span<byte> horizontal = stackalloc byte[17 * 16];
            Span<byte> samples = stackalloc byte[17];
            samples = samples[..(size + 1)];
            for (int row = 0; row <= size; row++)
            {
                int sourceOffset = Math.Clamp(sourceY + row, 0, height - 1) * width;
                for (int column = 0; column <= size; column++)
                {
                    samples[column] = reference[sourceOffset + Math.Clamp(sourceX + column, 0, width - 1)];
                }
                for (int column = 0; column < size; column++)
                {
                    horizontal[row * size + column] = QuarterSample(samples, column, phaseX, noRounding);
                }
            }

            for (int column = 0; column < size; column++)
            {
                for (int row = 0; row <= size; row++) { samples[row] = horizontal[row * size + column]; }
                for (int row = 0; row < size; row++)
                {
                    int index = (y + row) * width + x + column;
                    int value = QuarterSample(samples, row, phaseY, noRounding);
                    output[index] = (byte)(average ? (output[index] + value + 1) / 2 : value);
                }
            }
        }

        private static byte QuarterSample(ReadOnlySpan<byte> line, int position, int phase, bool noRounding)
        {
            if (phase == 0) { return line[position]; }
            ReadOnlySpan<int> weights = [-1, 3, -6, 20, 20, -6, 3, -1];
            int sum = 0;
            for (int tap = 0; tap < weights.Length; tap++)
            {
                int index = position + tap - 3;
                if (index < 0) { index = -1 - index; }
                if (index >= line.Length) { index = 2 * line.Length - 1 - index; }
                sum += line[index] * weights[tap];
            }
            int bias = noRounding ? 0 : 1;
            int filtered = Math.Clamp((sum + 15 + bias) >> 5, 0, 255);
            return (byte)((phase & 1) == 0 ? filtered : (filtered + line[position + (phase >> 1)] + bias) / 2);
        }

        [Theory]
        [InlineData(8)]
        [InlineData(16)]
        public void GlobalTranslationMatchesBilinearFormulaAtEveryPrecision(int size)
        {
            const int stride = 48, height = 48, width = 45, visibleHeight = 43, x = 8, y = 16;
            Random random = new(610);
            byte[] reference = new byte[stride * height], initial = new byte[stride * height];
            byte[] actual = new byte[initial.Length], expected = new byte[initial.Length];
            random.NextBytes(reference); random.NextBytes(initial);
            (int X, int Y)[] origins = [(9, 8), (10, -2), (13, height - size + 2), (-2, 4),
                (stride - size, 15), (width + 2, visibleHeight + 2), (-size - 2, -size - 2)];

            for (int bits = 1; bits <= 4; bits++)
            {
                int scale = 1 << bits;
                foreach ((int sourceX, int sourceY) in origins)
                {
                    for (int phaseY = 0; phaseY < scale; phaseY++)
                    {
                        for (int phaseX = 0; phaseX < scale; phaseX++)
                        {
                            int motionX = (sourceX - x) * scale + phaseX, motionY = (sourceY - y) * scale + phaseY;
                            Mpeg4GlobalMotion translation = new(new(motionX, motionX, scale, 0),
                                new(motionY, motionY, 0, scale), bits, 0, false);
                            for (int rounding = 0; rounding <= 1; rounding++)
                            {
                                initial.CopyTo(actual, 0);
                                initial.CopyTo(expected, 0);
                                translation.PredictPlane(actual, reference, stride, height, width, visibleHeight,
                                    x, y, size, noRounding: rounding == 1, chroma: false);
                                int startX = Math.Clamp(sourceX, -size, width), startY = Math.Clamp(sourceY, -size, visibleHeight);
                                int fx = startX == width ? 0 : phaseX, fy = startY == visibleHeight ? 0 : phaseY;
                                for (int row = 0; row < size; row++)
                                {
                                    int top = Math.Clamp(startY + row, 0, height - 1) * stride;
                                    int bottom = Math.Clamp(startY + row + 1, 0, height - 1) * stride;
                                    for (int column = 0; column < size; column++)
                                    {
                                        int left = Math.Clamp(startX + column, 0, stride - 1);
                                        int right = Math.Clamp(startX + column + 1, 0, stride - 1);
                                        int value = (scale - fx) * (scale - fy) * reference[top + left]
                                            + fx * (scale - fy) * reference[top + right]
                                            + (scale - fx) * fy * reference[bottom + left]
                                            + fx * fy * reference[bottom + right];
                                        expected[(y + row) * stride + x + column] = (byte)((value + scale * scale / 2 - rounding) / (scale * scale));
                                    }
                                }
                                Assert.Equal(expected, actual);
                            }
                        }
                    }
                }
            }
        }
    }
}
