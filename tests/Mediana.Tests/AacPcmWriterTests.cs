// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;

namespace Mediana.Tests
{
    public class AacPcmWriterTests
    {
        [Fact]
        public void StereoNarrowingPreservesSignedZeroAndRoundsEachLaneLikeAScalarCast()
        {
            double midpoint = 1 + Math.ScaleB(1, -24);
            double[] left = [-0.0, midpoint, double.BitIncrement(midpoint), float.MaxValue, 0.0, -midpoint, -float.Epsilon, -0.25];
            double[] right = [0.0, -midpoint, -double.BitIncrement(midpoint), -float.MaxValue, -0.0, midpoint, float.Epsilon, 0.25];
            float[] output = new float[left.Length * 2];

            AacPcmWriter.WriteChannel(left, output, 0, 2);
            AacPcmWriter.WriteChannel(right, output, 1, 2);

            for (int index = 0; index < left.Length; index++)
            {
                Assert.Equal(BitConverter.SingleToInt32Bits((float)left[index]), BitConverter.SingleToInt32Bits(output[2 * index]));
                Assert.Equal(BitConverter.SingleToInt32Bits((float)right[index]), BitConverter.SingleToInt32Bits(output[2 * index + 1]));
            }
        }

        [Theory]
        [InlineData(1, 32)]
        [InlineData(2, 64)]
        [InlineData(2, 1024)]
        [InlineData(2, 17)]
        [InlineData(6, 1024)]
        public void WritingSuccessiveSlotsInterleavesOnlyTheSelectedSamples(int channels, int count)
        {
            int length = channels * count;
            float[] output = new float[length * 2 + 2];
            Array.Fill(output, -1);
            double[] samples = new double[count];
            for (int slot = 0; slot < 2; slot++)
            {
                for (int channel = 0; channel < channels; channel++)
                {
                    for (int i = 0; i < count; i++)
                    {
                        samples[i] = slot * length + i * channels + channel + 0.25;
                    }
                    AacPcmWriter.WriteChannel(samples, output.AsSpan(1 + slot * length, length), channel, channels);
                }
            }
            Assert.Equal(-1, output[0]);
            Assert.Equal(-1, output[^1]);
            for (int i = 0; i < 2 * length; i++)
            {
                Assert.Equal(i + 0.25f, output[i + 1]);
            }
        }

        [Theory]
        [InlineData(0, double.NaN)]
        [InlineData(1, double.NegativeInfinity)]
        [InlineData(1, double.MaxValue)]
        public void InvalidPcmFailsDuringOutputAndPreroll(int channel, double sample)
        {
            double[] samples = new double[32];
            samples[17] = sample;
            Assert.Throws<InvalidDataException>(() => AacPcmWriter.WriteChannel(samples, new float[64], channel, 2));
            Assert.Throws<InvalidDataException>(() => AacPcmWriter.WriteChannel(samples, [], channel, 2));
        }
    }
}
