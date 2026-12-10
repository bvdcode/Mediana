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
                System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(source.AsSpan())));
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
            int[] working = new int[HevcInterpolation.GetWorkingSampleCount(width, 1, false)];

            HevcInterpolation.Predict<byte, ByteSampleFormat>(new(source, source.Length, 1),
                -2, int.MinValue, 2, fractionY, false, 8, width, 1, output.AsSpan(1, width), working);

            Assert.Equal(expected, output[1..^1]);
            Assert.Equal(int.MinValue, output[0]);
            Assert.Equal(int.MinValue, output[^1]);
        }
    }
}
