// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Tests
{
    public class H264InverseReconstructionTests
    {
        [Theory]
        [InlineData(false, 4, 7)]
        [InlineData(false, 16, 21)]
        [InlineData(true, 8, 13)]
        [InlineData(true, 16, 4)]
        public void StridedReconstructionMatchesWideTransform(bool separateDc, int predictionStride, int stride)
        {
            Random random = new(43199);
            int[] levels = new int[separateDc ? 15 : 16];
            int[] residual = new int[16];
            byte[] prediction = new byte[predictionStride * 3 + 4];
            byte[] actual = new byte[stride * 4 + 5];
            byte[] alignedPrediction = new byte[stride * 4];
            byte[] source = new byte[stride * 4];
            for (int qp = 0; qp <= 51; qp++)
            {
                for (int index = 0; index < 35; index++)
                {
                    random.NextBytes(prediction);
                    random.NextBytes(source);
                    Array.Clear(levels);
                    if (index < levels.Length)
                    {
                        levels[index] = random.Next(-128, 129);
                    }
                    else if (index > 16)
                    {
                        for (int i = 0; i < levels.Length; i++)
                        {
                            levels[i] = random.Next(-16384, 16385);
                        }
                    }
                    int? dc = null;
                    if (separateDc)
                    {
                        dc = index % 3 == 0 ? random.Next(-(1 << 27), (1 << 27) + 1) : random.Next(-512, 513);
                    }
                    H264InverseTransform.Residual4x4(levels, qp, residual, dc);
                    actual.AsSpan().Fill(117);
                    byte[] expected = actual.ToArray();
                    int expectedError = 0;
                    for (int y = 0; y < 4; y++)
                    {
                        prediction.AsSpan(y * predictionStride, 4).CopyTo(alignedPrediction.AsSpan(y * stride, 4));
                        for (int x = 0; x < 4; x++)
                        {
                            int offset = y * stride + x;
                            byte sample = (byte)Math.Clamp(alignedPrediction[offset] + residual[4 * y + x], 0, 255);
                            expected[3 + offset] = sample;
                            int error = source[offset] - sample;
                            expectedError += error * error;
                        }
                    }
                    Assert.True(H264InverseTransform.TryReconstruct4x4(levels, qp, dc, prediction, predictionStride, actual.AsSpan(3), stride));
                    Assert.Equal(expected, actual);

                    actual.AsSpan().Fill(117);
                    Assert.True(H264InverseTransform.TryReconstructAndMeasure(levels, qp, dc, alignedPrediction, source,
                        actual.AsSpan(3), stride, out int measuredError));
                    Assert.Equal(expectedError, measuredError);
                    Assert.Equal(expected, actual);
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FieldScanReconstructsEachFourByFourFrequencyInPlace(bool separateDc)
        {
            const int stride = 19;
            int[] levels = new int[separateDc ? 15 : 16];
            int[] residual = new int[16];
            byte[] pixels = new byte[3 * stride + 4];
            int? dc = separateDc ? -64 : null;
            for (int qp = 0; qp <= 51; qp++)
            {
                for (int index = 0; index < levels.Length; index++)
                {
                    levels[index] = index % 2 == 0 ? -31 : 29;
                    pixels.AsSpan().Fill(127);
                    H264InverseTransform.Residual4x4(levels, qp, residual, dc, field: true);
                    Assert.True(H264InverseTransform.TryReconstruct4x4(levels, qp, dc, pixels, stride, pixels, stride, field: true));
                    for (int sample = 0; sample < residual.Length; sample++)
                    {
                        int expected = Math.Clamp(127 + residual[sample], 0, 255);
                        Assert.Equal(expected, pixels[sample / 4 * stride + sample % 4]);
                    }
                    levels[index] = 0;
                }
            }
        }

        [Theory]
        [InlineData(false, int.MinValue)]
        [InlineData(true, -16385)]
        [InlineData(true, 16385)]
        public void OutOfRangeFourByFourLevelsLeaveTheDestinationUntouched(bool separateDc, int level)
        {
            int[] levels = new int[separateDc ? 15 : 16];
            levels[^1] = level;
            byte[] prediction = new byte[16];
            byte[] output = Enumerable.Repeat((byte)117, 16).ToArray();
            Assert.False(H264InverseTransform.TryReconstruct4x4(levels, 51, separateDc ? 0 : null,
                prediction, 4, output, 4, hasAc: true));
            Assert.All(output, value => Assert.Equal(117, value));
        }

        [Theory]
        [InlineData(8, 8, false)]
        [InlineData(13, 19, false)]
        [InlineData(8, 8, true)]
        [InlineData(13, 19, true)]
        public void PairedFourByFourReconstructionMatchesIndependentTransforms(int predictionStride, int stride, bool narrow)
        {
            if (narrow ? !Sse41.IsSupported : !Avx2.IsSupported)
            {
                return;
            }

            const byte padding = 117;
            Random random = new(92821);
            int[] levels = new int[32];
            int[] residual = new int[16];
            byte[] prediction = new byte[3 * predictionStride + 8];
            byte[] actual = new byte[3 * stride + 13];
            byte[] expected = new byte[actual.Length];
            int maximumQp = narrow ? 17 : 51;
            int maximumLevel = narrow ? 22 : 16384;
            for (int qp = 0; qp <= maximumQp; qp++)
            {
                random.NextBytes(prediction);
                actual.AsSpan().Fill(padding);
                expected.AsSpan().Fill(padding);
                for (int index = 0; index < levels.Length; index++)
                {
                    levels[index] = random.Next(-maximumLevel, maximumLevel + 1);
                }

                for (int block = 0; block < 2; block++)
                {
                    H264InverseTransform.Residual4x4(levels.AsSpan(block * 16, 16), qp, residual);
                    for (int y = 0; y < 4; y++)
                    {
                        for (int x = 0; x < 4; x++)
                        {
                            int column = block * 4 + x;
                            int predicted = prediction[y * predictionStride + column];
                            expected[3 + y * stride + column] = (byte)Math.Clamp(predicted + residual[y * 4 + x], 0, 255);
                        }
                    }
                }

                bool reconstructed = narrow
                    ? H264InverseTransform.TryReconstructNarrowFramePair(levels, qp, prediction, predictionStride, actual.AsSpan(3), stride)
                    : H264InverseTransform.TryReconstructFramePair(levels, qp, prediction, predictionStride, actual.AsSpan(3), stride);
                Assert.True(reconstructed);
                Assert.Equal(expected, actual);
            }

            Array.Fill(levels, 1);
            levels[19] = narrow ? int.MinValue : 16385;
            actual.AsSpan().Fill(padding);
            bool accepted = narrow
                ? H264InverseTransform.TryReconstructNarrowFramePair(levels, 0, prediction, predictionStride, actual.AsSpan(3), stride)
                : H264InverseTransform.TryReconstructFramePair(levels, 51, prediction, predictionStride, actual.AsSpan(3), stride);
            Assert.False(accepted);
            Assert.All(actual, sample => Assert.Equal(padding, sample));
        }

        [Theory]
        [InlineData(8, 8, false, false)]
        [InlineData(13, 19, false, false)]
        [InlineData(17, 17, true, false)]
        [InlineData(8, 8, false, true)]
        [InlineData(13, 19, false, true)]
        [InlineData(17, 17, true, true)]
        public void EightByEightReconstructionPreservesStridesAndSignedRounding(int predictionStride, int stride, bool inPlace, bool field)
        {
            if (!H264VectorInverse8x8.IsSupported)
            {
                return;
            }

            Random random = new(9137);
            int[] coefficients = new int[64];
            int[] residual = new int[64];
            byte[] prediction = new byte[7 * predictionStride + 8];
            byte[] output = new byte[7 * stride + 13];
            for (int qp = 0; qp <= 51; qp++)
            {
                random.NextBytes(prediction);
                output.AsSpan().Fill(117);
                if (inPlace)
                {
                    prediction.CopyTo(output, 2);
                }
                for (int i = 0; i < coefficients.Length; i++)
                {
                    coefficients[i] = random.Next(-128, 129);
                }

                H264InverseTransform8x8.Residual(coefficients, qp, residual, field: field);
                byte[] expected = output.ToArray();
                for (int y = 0; y < 8; y++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        expected[2 + y * stride + x] = (byte)Math.Clamp(
                            (long)prediction[y * predictionStride + x] + residual[8 * y + x], 0, 255);
                    }
                }

                ReadOnlySpan<byte> input = inPlace ? output.AsSpan(2) : prediction;
                Assert.True(H264VectorInverse8x8.TryWrite(coefficients, qp, input, predictionStride, output.AsSpan(2), stride, field: field));
                Assert.Equal(expected, output);
            }
        }

        [Fact]
        public void OversizedEightByEightCoefficientLeavesDestinationUntouched()
        {
            int[] coefficients = new int[64];
            coefficients[61] = int.MaxValue;
            byte[] output = Enumerable.Repeat((byte)117, 64).ToArray();
            Assert.False(H264VectorInverse8x8.TryWrite(coefficients, 51, output, 8, output, 8));
            Assert.All(output, value => Assert.Equal(117, value));
        }

        [Theory]
        [InlineData(16385, 0)]
        [InlineData(-16385, 0)]
        [InlineData(1, int.MinValue)]
        [InlineData(1, int.MaxValue)]
        public void WideCoefficientLeavesDestinationUntouched(int level, int dc)
        {
            int[] levels = new int[15];
            levels[6] = level;
            byte[] output = Enumerable.Repeat((byte)57, 16).ToArray();
            Assert.False(H264InverseTransform.TryReconstruct4x4(levels, 51, dc, new byte[16], 4, output, 4));
            Assert.All(output, sample => Assert.Equal((byte)57, sample));
        }
    }
}
