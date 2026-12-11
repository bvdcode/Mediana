// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1.Tests
{
    [Collection("Allocation")]
    public class Av1InterPrecisionTests
    {
        [Fact]
        public void ConvolutionWarpAndCompoundMatchIndependentNativePrecisions()
        {
            Assert.Equal(313152, Av1InterPrecisionTestInput.Verify(Path.Combine(AppContext.BaseDirectory, "Data")));
        }

        [Theory]
        [InlineData(8, 4)]
        [InlineData(10, 4)]
        [InlineData(12, 2)]
        public void WeightedCompoundRoundsAndClipsBothVectorAndTail(int depth, int postShift)
        {
            if (depth == 8)
            {
                VerifyWeightedRow<byte>(depth, postShift);
            }
            else
            {
                VerifyWeightedRow<ushort>(depth, postShift);
            }
        }

        private static void VerifyWeightedRow<T>(int depth, int postShift) where T : unmanaged, IBinaryInteger<T>
        {
            const int width = 12;
            Span<ushort> prediction = stackalloc ushort[width * 2];
            Span<int> first = stackalloc int[width];
            Span<int> second = stackalloc int[width];
            Span<T> pixels = stackalloc T[width + 2];
            pixels.Fill(T.One);
            prediction[..width].Fill(ushort.MaxValue);
            int maximum = (1 << depth) - 1;
            int shift = postShift + 4;
            for (int column = 0; column < width; column++)
            {
                first[column] = (column % 3 - 1) * (maximum + 25) << (postShift + 7);
                second[column] = (maximum - column * 7) << (postShift + 7);
            }
            Av1CompoundBlend<T> store = new(prediction, bitDepth: depth);
            store.WriteConvolvedRow(pixels.Slice(1, width), first, 1);
            Av1CompoundBlend<T> blend = new(prediction, new(new(13, 3)), bitDepth: depth);
            blend.WriteConvolvedRow(pixels.Slice(1, width), second, 1);
            for (int column = 0; column < width; column++)
            {
                int weighted = 13 * (first[column] >> 7) + 3 * (second[column] >> 7);
                int expected = Math.Clamp((weighted + (1 << (shift - 1))) >> shift, 0, maximum);
                Assert.Equal(T.CreateTruncating(expected), pixels[column + 1]);
            }
            Assert.Equal(T.One, pixels[0]);
            Assert.Equal(T.One, pixels[^1]);
            Assert.Equal(-1, prediction[..width].IndexOfAnyExcept(ushort.MaxValue));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(7)]
        [InlineData(9)]
        [InlineData(11)]
        [InlineData(13)]
        public void RejectsUnsupportedPrecision(int depth)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new Av1InterPrecision<ushort>(depth));
        }

        [Theory]
        [InlineData(10)]
        [InlineData(12)]
        public void RejectsHighPrecisionByteStorage(int depth)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new Av1InterPrecision<byte>(depth));
        }
    }
}
