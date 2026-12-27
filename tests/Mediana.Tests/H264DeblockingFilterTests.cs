// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264DeblockingFilterTests
    {
        [Theory]
        [InlineData(false, 8)]
        [InlineData(false, 11)]
        [InlineData(true, 4)]
        [InlineData(true, 7)]
        public void ChromaNeedsOnlyTwoSamplesOnEachSideOfTheEdge(bool vertical, int stride)
        {
            if (!System.Runtime.Intrinsics.X86.Ssse3.IsSupported)
            {
                return;
            }

            int width = vertical ? 4 : 8;
            int height = vertical ? 8 : 4;
            int offset = vertical ? 2 : 16;
            byte[] actual = new byte[(height - 1) * stride + width];
            byte[] reference = new byte[8 * 8];
            for (int row = 0; row < height; row++)
            {
                for (int column = 0; column < width; column++)
                {
                    int distance = vertical ? column : row;
                    int lane = vertical ? row : column;
                    byte sample = (byte)(80 + lane * 3 + (distance < 2 ? 0 : 12));
                    reference[offset + row * 8 + column] = sample;
                    actual[row * stride + column] = sample;
                }
            }

            H264DeblockingThresholds limits = new(255, 18, 13, 17, 25);
            H264DeblockingFilter.ApplyScalar<byte>(reference, offset * 2, 8, vertical, true, 2, [1, 4, 0, 2], limits, 255);
            H264DeblockingVector.Chroma8(actual, vertical ? 2 : 2 * stride, stride, vertical, 0x02000401, limits);
            for (int row = 0; row < height; row++)
            {
                Assert.Equal<byte>(reference.AsSpan(offset + row * 8, width), actual.AsSpan(row * stride, width));
            }
        }

        [Fact]
        public void EveryMixedBoundaryStrengthAndOrientationMatchesIndependentEquations() => H264DeblockingFilterTestInput.Verify();

        [Fact]
        public void EdgeFilteringAllocatesNoHeapStorage() => H264DeblockingFilterTestInput.VerifyAllocation();

        [Fact]
        public void HorizontalLumaAvx2MatchesScalarForStrongAndNormalSegments()
        {
            if (!System.Runtime.Intrinsics.X86.Avx2.IsSupported)
            {
                return;
            }

            const int stride = 32;
            const int start = 4 * stride + 4;
            H264DeblockingThresholds limits = new(255, 18, 13, 17, 25);
            Random random = new(9142);
            Span<byte> strengths = stackalloc byte[4];
            for (int iteration = 0; iteration < 128; iteration++)
            {
                byte[] actual = new byte[stride * 12];
                random.NextBytes(actual);
                byte[] expected = (byte[])actual.Clone();
                for (int index = 0; index < strengths.Length; index++)
                {
                    strengths[index] = (byte)random.Next(5);
                }
                strengths[iteration & 3] = 4;
                H264DeblockingFilter.ApplyScalar<byte>(expected, start, stride, false, false, 4, strengths, limits, 255);
                H264DeblockingFilter.Apply(actual, start, stride, false, false, 4, strengths, limits);
                Assert.Equal(expected, actual);
            }
        }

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
