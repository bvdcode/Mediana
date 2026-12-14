// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264DeblockingFilterTests
    {
        [Fact]
        public void EveryMixedBoundaryStrengthAndOrientationMatchesIndependentEquations() => H264DeblockingFilterTestInput.Verify();

        [Fact]
        public void EdgeFilteringAllocatesNoHeapStorage() => H264DeblockingFilterTestInput.VerifyAllocation();

        [Theory]
        [InlineData(10, false)]
        [InlineData(10, true)]
        [InlineData(12, false)]
        [InlineData(12, true)]
        [InlineData(14, false)]
        public void WideFilteringMatchesScalarWithMixedStrengths(int depth, bool chroma)
        {
            int maximum = (1 << depth) - 1;
            int scale = 1 << (depth - 8);
            int segment = chroma ? 2 : 4;
            int stride = 4 * segment + 3;
            int start = 4 * stride + 1;
            H264DeblockingThresholds limits = new(255 * scale, 18 * scale, 13 * scale, 17 * scale, 25 * scale);
            Random random = new(5784);
            ushort[] actual = new ushort[stride * 8];
            ushort[] expected = new ushort[actual.Length];
            int verticalStride = 11;
            ushort[] vertical = new ushort[verticalStride * 4 * segment];
            ushort[] verticalExpected = new ushort[vertical.Length];
            Span<byte> strengths = stackalloc byte[4];
            for (int combination = 0; combination < 625; combination++)
            {
                int remainder = combination;
                for (int group = 0; group < strengths.Length; group++)
                {
                    strengths[group] = (byte)(remainder % 5);
                    remainder /= 5;
                }
                for (int column = 0; column < stride; column++)
                {
                    int center = (column % 4) switch { 0 => 0, 1 => maximum, _ => random.Next(maximum) };
                    for (int row = 0; row < 8; row++)
                    {
                        actual[row * stride + column] = (ushort)Math.Clamp(center + random.Next(-18 * scale, 18 * scale), 0, maximum);
                    }
                }
                actual.CopyTo(expected, 0);
                for (int row = 0; row < segment * 4; row++)
                {
                    for (int column = 0; column < 8; column++)
                    {
                        vertical[row * verticalStride + column + 1] = actual[column * stride + row + 1];
                    }
                }
                H264DeblockingFilter.ApplyScalar<ushort>(expected, start, stride, false, chroma, segment, strengths, limits, maximum);
                H264DeblockingFilter.Apply(actual, start, stride, false, chroma, segment, strengths, limits, maximum);
                Assert.Equal(expected, actual);

                vertical.CopyTo(verticalExpected, 0);
                H264DeblockingFilter.ApplyScalar<ushort>(verticalExpected, 5, verticalStride, true, chroma, segment, strengths, limits, maximum);
                H264DeblockingFilter.Apply(vertical, 5, verticalStride, true, chroma, segment, strengths, limits, maximum);
                Assert.Equal(verticalExpected, vertical);
            }
        }
    }
}
