// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264HighPrecisionReconstructionTests
    {
        [Theory]
        [InlineData(9, false)]
        [InlineData(10, true)]
        [InlineData(11, false)]
        [InlineData(12, true)]
        [InlineData(13, false)]
        [InlineData(14, true)]
        public void EightByEightMatchesWideArithmeticThroughMaximumQp(int depth, bool inPlace)
        {
            if (!H264VectorInverse8x8.IsSupported)
            {
                return;
            }

            const int stride = 13;
            int pitch = inPlace ? stride : 9;
            int maximum = (1 << depth) - 1;
            Random random = new(193 + depth);
            int[] coefficients = new int[64];
            int[] residual = new int[64];
            ushort[] prediction = new ushort[7 * pitch + 8];
            ushort[] actual = new ushort[7 * stride + 11];
            for (int qp = 0; qp <= new H264Quantizer(depth).Maximum; qp++)
            {
                FillPrediction(random, prediction, maximum);
                actual.AsSpan().Fill(ushort.MaxValue);
                if (inPlace)
                {
                    prediction.CopyTo(actual, 1);
                }
                for (int i = 0; i < coefficients.Length; i++)
                {
                    coefficients[i] = random.Next(-128, 129);
                }
                H264InverseTransform8x8.Residual(coefficients, qp, residual, depth);
                ushort[] expected = Reference(actual, prediction, pitch, residual, stride, 8, maximum);
                ReadOnlySpan<ushort> input = inPlace ? actual.AsSpan(1) : prediction;
                Assert.True(H264VectorInverse8x8.TryWrite(coefficients, qp, MemoryMarshal.AsBytes(input), pitch,
                    MemoryMarshal.AsBytes(actual.AsSpan(1)), stride, maximum));
                Assert.Equal(expected, actual);
            }
        }

        [Fact]
        public void EightByEightLevelsOutsideTheVectorRangeDoNotOverwritePrediction()
        {
            int[] coefficients = new int[64];
            coefficients[63] = int.MinValue;
            ushort[] samples = Enumerable.Repeat((ushort)801, 64).ToArray();
            Span<byte> bytes = MemoryMarshal.AsBytes(samples.AsSpan());
            Assert.False(H264VectorInverse8x8.TryWrite(coefficients, 87, bytes, 8, bytes, 8, 16383));
            Assert.All(samples, value => Assert.Equal(801, value));
        }

        private static void FillPrediction(Random random, Span<ushort> prediction, int maximum)
        {
            for (int i = 0; i < prediction.Length; i++)
            {
                prediction[i] = (ushort)random.Next(maximum + 1);
            }
        }

        private static ushort[] Reference(ushort[] output, ushort[] prediction, int pitch,
            int[] residual, int stride, int size, int maximum)
        {
            ushort[] expected = output.ToArray();
            for (int row = 0; row < size; row++)
            {
                for (int x = 0; x < size; x++)
                {
                    long sum = (long)prediction[row * pitch + x] + residual[row * size + x];
                    expected[1 + row * stride + x] = (ushort)Math.Clamp(sum, 0, maximum);
                }
            }
            return expected;
        }
    }
}
