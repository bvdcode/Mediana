// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264HighPrecisionReconstructionTests
    {
        [Theory]
        [InlineData(9, false, false)]
        [InlineData(10, true, false)]
        [InlineData(11, false, false)]
        [InlineData(12, true, false)]
        [InlineData(13, false, false)]
        [InlineData(14, true, false)]
        [InlineData(9, false, true)]
        [InlineData(10, true, true)]
        [InlineData(11, false, true)]
        [InlineData(12, true, true)]
        [InlineData(13, false, true)]
        [InlineData(14, true, true)]
        public void EightByEightMatchesWideArithmeticThroughMaximumQp(int depth, bool inPlace, bool field)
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
                H264InverseTransform8x8.Residual(coefficients, qp, residual, depth, field);
                ushort[] expected = Reference(actual, prediction, pitch, residual, stride, 8, maximum);
                ReadOnlySpan<ushort> input = inPlace ? actual.AsSpan(1) : prediction;
                Assert.True(H264VectorInverse8x8.TryWrite(coefficients, qp, MemoryMarshal.AsBytes(input), pitch,
                    MemoryMarshal.AsBytes(actual.AsSpan(1)), stride, maximum, field));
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

        [Theory]
        [InlineData(9, false, false)]
        [InlineData(10, true, false)]
        [InlineData(11, false, false)]
        [InlineData(12, true, false)]
        [InlineData(13, false, false)]
        [InlineData(14, true, false)]
        [InlineData(9, false, true)]
        [InlineData(10, true, true)]
        [InlineData(11, false, true)]
        [InlineData(12, true, true)]
        [InlineData(13, false, true)]
        [InlineData(14, true, true)]
        public void FourByFourMatchesWideArithmeticWithSeparateAndCombinedDc(int depth, bool inPlace, bool field)
        {
            const int stride = 11;
            int pitch = inPlace ? stride : 7;
            int maximum = (1 << depth) - 1;
            Random random = new(619 + depth);
            int[] levels = new int[16];
            int[] residual = new int[16];
            ushort[] prediction = new ushort[3 * pitch + 4];
            ushort[] actual = new ushort[3 * stride + 6];
            for (int qp = 0; qp <= new H264Quantizer(depth).Maximum; qp++)
            {
                FillPrediction(random, prediction, maximum);
                for (int index = 0; index < levels.Length; index++)
                {
                    levels[index] = random.Next(-255, 256);
                }
                foreach (int? dc in new int?[] { null, -134217728, 0, 389, 134217728 })
                {
                    actual.AsSpan().Fill(ushort.MaxValue);
                    if (inPlace)
                    {
                        prediction.CopyTo(actual, 1);
                    }
                    ReadOnlySpan<int> input = dc.HasValue ? levels.AsSpan(1) : levels;
                    H264InverseTransform.Residual4x4(input, qp, residual, dc, depth, field);
                    ushort[] expected = Reference(actual, prediction, pitch, residual, stride, 4, maximum);
                    ReadOnlySpan<ushort> predicted = inPlace ? actual.AsSpan(1) : prediction;
                    Assert.True(H264InverseTransform.TryReconstruct4x4(input, qp, dc, MemoryMarshal.AsBytes(predicted),
                        pitch, MemoryMarshal.AsBytes(actual.AsSpan(1)), stride, maximum: maximum, field: field));
                    Assert.Equal(expected, actual);
                }
            }
        }

        [Theory]
        [InlineData(63, 4097)]
        [InlineData(75, -1025)]
        [InlineData(87, 257)]
        [InlineData(87, int.MinValue)]
        public void FourByFourBoundsAccountForTheQuantizerBeforeWriting(int qp, int level)
        {
            int[] coefficients = new int[16];
            coefficients[15] = level;
            ushort[] samples = Enumerable.Repeat((ushort)801, 16).ToArray();
            Span<byte> bytes = MemoryMarshal.AsBytes(samples.AsSpan());
            Assert.False(H264InverseTransform.TryReconstruct4x4(coefficients, qp, null, bytes, 4, bytes, 4,
                maximum: 16383));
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
