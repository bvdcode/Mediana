// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;

namespace Mediana.Tests
{
    public class JpegInverseTransformTests
    {
        [Fact]
        public void SparseAndDenseBlocksMatchFullPrecisionDefinitionIncludingWideTables()
        {
            const int stride = 11;
            int[] values = new int[64];
            int[] quantization = new int[64];
            byte[] result = new byte[stride * 8];
            byte[] expected = new byte[stride * 8];
            Random random = new(859);
            for (int block = 0; block < 1024; block++)
            {
                for (int i = 0; i < 64; i++)
                {
                    int amplitude = block % 3 == 0 ? 1024 : 16;
                    values[i] = random.Next(64) < block % 65 ? random.Next(1 - amplitude, amplitude) : 0;
                    quantization[i] = random.Next(1, block % 5 == 0 ? 65536 : 32);
                }
                values[0] = random.Next(-2048, 2048);
                Reference(values, quantization, expected, stride);
                JpegInverseTransform.Write(values, quantization, result, stride);
                Assert.Equal(expected, result);
            }
        }

        [Fact]
        public void SymmetricFrequenciesAtHalfPixelBoundariesRoundLikeTheFullTransform()
        {
            int[] values = new int[64];
            int[] quantization = Enumerable.Repeat(1, 64).ToArray();
            byte[] result = new byte[64];
            byte[] expected = new byte[64];
            foreach (int frequency in new[] { 4, 32, 36 })
            {
                for (int dc = -1000; dc <= 1000; dc += 8)
                {
                    values[0] = dc;
                    values[frequency] = 4;
                    Reference(values, quantization, expected, 8);
                    JpegInverseTransform.Write(values, quantization, result, 8);
                    Assert.Equal(expected, result);
                }
                values[frequency] = 0;
            }
        }

        private static void Reference(int[] values, int[] quantization, byte[] output, int stride)
        {
            Span<double> horizontal = stackalloc double[64];
            horizontal.Clear();
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    for (int k = 0; k < 8; k++)
                    {
                        int index = 8 * y + k;
                        horizontal[y * 8 + x] += values[index] * (double)quantization[index] * JpegTransform.Basis[8 * x + k];
                    }
                }
            }
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    double sum = 0;
                    for (int k = 0; k < 8; k++)
                    {
                        sum += horizontal[k * 8 + x] * JpegTransform.Basis[8 * y + k];
                    }
                    output[y * stride + x] = (byte)Math.Clamp(sum + 128.5, 0, 255);
                }
            }
        }
    }
}
