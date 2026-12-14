// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264Intra16Tests
    {
        [Theory]
        [InlineData(9, 16)]
        [InlineData(10, 34)]
        [InlineData(12, 65)]
        [InlineData(14, 128)]
        public void HighDepthIntraDcMatchesWideRoundingAndPreservesOtherRows(int depth, int stride)
        {
            int maximum = (1 << depth) - 1;
            int[] dc = [int.MinValue, -33, -32, -31, 0, 0, 0, 0, 31, 32, 33, int.MaxValue, 64, -64, maximum << 6, -maximum << 6];
            Random random = new(731);
            ushort[] samples = new ushort[16 * stride + 2];
            ushort[] expected = new ushort[samples.Length];
            for (int iteration = 0; iteration < 64; iteration++)
            {
                for (int index = 0; index < samples.Length; index++)
                {
                    samples[index] = (ushort)random.Next(maximum + 1);
                }
                samples.CopyTo(expected, 0);
                for (int y = 0; y < 16; y++)
                {
                    for (int x = 0; x < 16; x++)
                    {
                        int index = 1 + y * stride + x;
                        long delta = ((long)dc[y / 4 * 4 + x / 4] + 32) >> 6;
                        expected[index] = (ushort)Math.Clamp(samples[index] + delta, 0, maximum);
                    }
                }
                H264Intra16Reconstruction.AddHighPrecisionDc(samples.AsSpan(1), stride, maximum, dc);
                Assert.Equal(expected, samples);
                for (int block = 0; block < dc.Length; block++)
                {
                    dc[block] = random.Next(-maximum * 128, maximum * 128);
                }
            }
        }

        [Fact]
        public void ForwardDcMatchesDirectHadamardMatrixAcrossEveryQuantizer()
        {
            int[,] matrix = { { 1, 1, 1, 1 }, { 1, 1, -1, -1 }, { 1, -1, -1, 1 }, { 1, -1, 1, -1 } };
            int[] scan = [0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15];
            int[] factors = [13107, 11916, 10082, 9362, 8192, 7282];
            Random random = new(491203);
            int[] input = new int[16];
            int[] expected = new int[16];
            int[] actual = new int[16];
            for (int qp = 0; qp <= 51; qp++)
            {
                for (int example = 0; example < 40; example++)
                {
                    for (int index = 0; index < input.Length; index++)
                    {
                        input[index] = random.Next(-4080, 4081);
                    }
                    int shift = 16 + qp / 6;
                    for (int index = 0; index < 16; index++)
                    {
                        int row = scan[index] / 4;
                        int column = scan[index] % 4;
                        long sum = 0;
                        for (int y = 0; y < 4; y++)
                        {
                            for (int x = 0; x < 4; x++)
                            {
                                sum += matrix[row, y] * (long)input[y * 4 + x] * matrix[column, x];
                            }
                        }
                        long value = (sum + 1) >> 1;
                        long magnitude = (Math.Abs(value) * factors[qp % 6] + (1L << shift) / 3) >> shift;
                        expected[index] = checked((int)(value < 0 ? -magnitude : magnitude));
                    }
                    H264ForwardTransform.LumaDc(input, qp, actual);
                    Assert.Equal(expected, actual);
                }
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(12)]
        [InlineData(26)]
        [InlineData(38)]
        [InlineData(51)]
        public async Task Intra16SyntaxMatchesTheDecoderAndReconstruction(int qp)
        {
            (byte[] transport, byte[] pixels) = await H264Intra16TestInput.EncodeAsync(qp);
            Assert.NotEmpty(transport);
            Assert.Equal(3072, pixels.Length);
            byte[] expected = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "H264", $"intra16-qp{qp}.yuv"));
            Assert.Equal(expected, pixels);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(12)]
        [InlineData(26)]
        [InlineData(38)]
        [InlineData(51)]
        public async Task CabacIntra16InBothSliceKindsPreservesIndependentPictures(int qp)
        {
            await H264Intra16TestInput.VerifyCabacAsync(Path.Combine(AppContext.BaseDirectory, "Data", "H264"), qp);
        }
    }
}
