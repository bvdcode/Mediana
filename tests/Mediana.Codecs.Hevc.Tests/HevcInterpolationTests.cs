// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Tests;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcInterpolationTests
    {
        [Fact]
        public void AllFractionalPhasesAndBordersMatchIndependentMainAndMain10Predictions()
        {
            Assert.Equal(1280, HevcInterpolationTestInput.Verify(Path.Combine(AppContext.BaseDirectory, "Data")));
        }

        [Fact]
        public void RepeatedInterpolationDoesNotAllocateManagedStorage()
        {
            AllocationMeasurementTestInput.Verify();
            string root = Path.Combine(AppContext.BaseDirectory, "Data");
            HevcInterpolationTestInput.Verify(root);
            Assert.Equal(1280, HevcInterpolationTestInput.Verify(root, true));
        }

        [Fact]
        public void InterpolationCannotOverwriteItsBorrowedReference()
        {
            byte[] source = new byte[256]; int[] output = new int[16];
            Assert.Throws<ArgumentException>(() => HevcInterpolation.Predict<byte, ByteSampleFormat>(
                new(source, 8, 8), 0, 0, 1, 1, false, 8, 4, 4, output,
                System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(source.AsSpan())));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        public void FractionalPredictionExtendsBothBordersAndWritesThePartialVector(int fractionY)
        {
            byte[] source = [5, 21, 9, 61, 165];
            int[] expected = [380, 104, 980, 984, 1264, 7700, 11224, 10300, 10664];
            int width = expected.Length;
            int[] output = new int[width + 2];
            Array.Fill(output, int.MinValue);
            short[] working = new short[HevcInterpolation.GetWorkingSampleCount(width, 1, false)];

            HevcInterpolation.Predict<byte, ByteSampleFormat>(new(source, source.Length, 1),
                -2, int.MinValue, 2, fractionY, false, 8, width, 1, output.AsSpan(1, width), working);

            Assert.Equal(expected, output[1..^1]);
            Assert.Equal(int.MinValue, output[0]);
            Assert.Equal(int.MinValue, output[^1]);
        }

        [Theory]
        [InlineData(10, 33_247)]
        [InlineData(12, 33_271)]
        [InlineData(13, 66_551)]
        [InlineData(14, 133_111)]
        [InlineData(15, 266_231)]
        [InlineData(16, 532_471)]
        public void TwoDimensionalWordPredictionKeepsUnroundedValues(int depth, int expected)
        {
            const int width = 8;
            const int taps = 8;
            short[] signs = [-1, 1, -1, 1, 1, -1, 1, -1];
            ushort[] source = new ushort[(width + taps - 1) * taps];
            ushort maximum = (ushort)((1 << depth) - 1);
            for (int row = 0; row < taps; row++)
            {
                for (int column = 0; column < taps; column++)
                {
                    source[row * (width + taps - 1) + column] = signs[row] == signs[column] ? maximum : (ushort)0;
                }
            }
            int[] output = new int[width];
            ReadOnlySamplePlaneView<ushort> reference = new(source, width + taps - 1, taps);
            int workingSamples = HevcInterpolation.GetWorkingSampleCount(width, 1, false);
            if (depth <= 12)
            {
                HevcInterpolation.Predict<ushort, WordSampleFormat>(reference,
                    3, 3, 2, 2, false, depth, width, 1, output, new short[workingSamples]);
            }
            else
            {
                HevcInterpolation.PredictWide(reference,
                    3, 3, 2, 2, false, depth, width, 1, output, new int[workingSamples]);
            }

            Assert.Equal(expected, output[0]);
        }
    }
}
