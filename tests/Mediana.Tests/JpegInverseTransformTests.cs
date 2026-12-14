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
            JpegInverseTransform transform = new(stackalloc double[JpegInverseTransform.WorkspaceSize]);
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
                transform.Write(values, quantization, result, stride);
                Assert.Equal(expected, result);
            }
        }

        [Fact]
        public void SymmetricFrequenciesAtHalfPixelBoundariesRoundLikeTheFullTransform()
        {
            JpegInverseTransform transform = new(stackalloc double[JpegInverseTransform.WorkspaceSize]);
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
                    transform.Write(values, quantization, result, 8);
                    Assert.Equal(expected, result);
                }
                values[frequency] = 0;
            }
        }

        [Fact]
        public void EveryFrequencyMatchesTheDefinitionAfterReusingTheSameWorkspace()
        {
            const int stride = 13;
            Span<double> scratch = stackalloc double[JpegInverseTransform.WorkspaceSize];
            JpegInverseTransform transform = new(scratch);
            int[] quantization = Enumerable.Repeat(1, 64).ToArray();
            int[] values = new int[64];
            byte[] result = Enumerable.Repeat((byte)211, stride * 7 + 8).ToArray();
            byte[] expected = (byte[])result.Clone();
            foreach (int amplitude in new[] { 1, -4, 17, -127, 1023, -1023 })
            {
                for (int frequency = 63; frequency > 0; frequency--)
                {
                    scratch.Fill(double.NaN);
                    values[frequency] = amplitude;
                    Reference(values, quantization, expected, stride);
                    transform.Write(values, quantization, result, stride);
                    Assert.Equal(expected, result);
                    values[frequency] = 0;
                }
            }
        }

        [Fact]
        public void HorizontalFrequenciesFillEveryRowIncludingAfterAChangeInOrientation()
        {
            const int stride = 15;
            JpegInverseTransform transform = new(stackalloc double[JpegInverseTransform.WorkspaceSize]);
            Random random = new(343);
            int[] quantization = Enumerable.Repeat(1, 64).ToArray();
            int[] values = new int[64];
            byte[] result = new byte[stride * 8];
            byte[] expected = new byte[stride * 8];
            for (int i = 0; i < 256; i++)
            {
                Array.Clear(values);
                int step = i % 2 == 0 ? 1 : 8;
                for (int k = 0; k < 8; k++)
                {
                    values[k * step] = random.Next(-64, 65);
                    quantization[k * step] = random.Next(1, 32);
                }
                Reference(values, quantization, expected, stride);
                transform.Write(values, quantization, result, stride);
                Assert.Equal(expected, result);
            }
        }

        [Fact]
        public void DenseBlocksWithMaximumQuantizationSaturateWithoutWrapping()
        {
            JpegInverseTransform transform = new(stackalloc double[JpegInverseTransform.WorkspaceSize]);
            int[] quantization = Enumerable.Repeat(65535, 64).ToArray();
            int[] values = new int[64];
            byte[] result = new byte[64];
            byte[] expected = new byte[64];
            for (int pixel = 0; pixel < 64; pixel++)
            {
                for (int k = 0; k < 64; k++)
                {
                    double x = JpegTransform.Basis[(pixel % 8) * 8 + k % 8];
                    double y = JpegTransform.Basis[(pixel / 8) * 8 + k / 8];
                    values[k] = Math.Sign(x * y) * 1023;
                }
                values[0] = 2047;
                for (int sign = 0; sign < 2; sign++)
                {
                    Reference(values, quantization, expected, 8);
                    transform.Write(values, quantization, result, 8);
                    Assert.Equal(expected, result);
                    for (int k = 0; k < 64; k++) { values[k] = -values[k]; }
                }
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
