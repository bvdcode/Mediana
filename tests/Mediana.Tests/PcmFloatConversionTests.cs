// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Processing.Audio;

namespace Mediana.Tests
{
    public class PcmFloatConversionTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(9)]
        [InlineData(17)]
        [InlineData(4099)]
        public void ConversionPreservesOrderTimingAndFloatBits(int length)
        {
            foreach (int channels in new[] { 1, 2, 3, 6 })
            {
                int count = length * channels;
                Check<byte>(count, channels, AudioSampleFormat.Unsigned8, [0, 255, 127, 128, 1], x => (x - 128) / 128d);
                Check<short>(count, channels, AudioSampleFormat.Signed16, [short.MinValue, -1, 0, 1, short.MaxValue], x => x / 32768d);
                Check<int>(count, channels, AudioSampleFormat.Signed32, [int.MaxValue, -1, 0, 29, int.MinValue, 16777217, -16777219],
                    x => x / 2147483648d);
                Check<float>(count, channels, AudioSampleFormat.Float32, [-0f, 0f, -2f, float.MaxValue, float.Epsilon], x => x);
                Check<double>(count, channels, AudioSampleFormat.Float64, [-0d, double.Epsilon, Math.PI, 0, -1, float.MinValue, 1e-32], x => x);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(16)]
        public void RejectsNonFiniteOutputInVectorAndTail(int index)
        {
            foreach (double invalid in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue })
            {
                MediaBufferAllocator allocator = new(4096);
                double[] samples = new double[17];
                samples[index] = invalid;
                using AudioFrame input = PcmConversionInput.Frame(allocator, samples, AudioSampleFormat.Float64, 1);
                long initial = allocator.AllocatedBytes;
                Assert.Throws<InvalidDataException>(() => AudioSampleConverter.Apply(input, AudioSampleFormat.Float32, AudioStorageLayout.Planar, allocator));
                byte[] output = new byte[2 * samples.Length * sizeof(float)];
                Assert.Throws<InvalidDataException>(() => PcmFloatConverter.Interleave(null, 0, input, 0, output, default));
                Assert.Equal(initial, allocator.AllocatedBytes);
            }
        }

        private static void Check<T>(int count, int channels, AudioSampleFormat format, T[] values, Func<T, double> normalize)
            where T : unmanaged
        {
            T[] samples = Enumerable.Range(0, count).Select(i => values[i % values.Length]).ToArray();
            MediaBufferAllocator allocator = new(1024 * 1024);
            using (AudioFrame input = PcmConversionInput.Frame(allocator, samples, format, channels))
            {
                if (channels == 1)
                {
                    CheckStereo(input, samples, normalize, allocator);
                }
                foreach (AudioStorageLayout layout in Enum.GetValues<AudioStorageLayout>())
                {
                    using AudioFrame output = AudioSampleConverter.Apply(input, AudioSampleFormat.Float32, layout, allocator);
                    Assert.Equal(input.Timestamp, output.Timestamp);
                    Assert.Equal(input.Duration, output.Duration);
                    Assert.Equal(input.Format.Channels, output.Format.Channels);
                    int planes = output.Format.PlaneCount;
                    for (int plane = 0; plane < planes; plane++)
                    {
                        ReadOnlySpan<int> bits = MemoryMarshal.Cast<byte, int>(output.GetPlane(plane).Span);
                        for (int i = 0; i < bits.Length; i++)
                        {
                            float expected = (float)normalize(samples[i * planes + plane]);
                            Assert.Equal(BitConverter.SingleToInt32Bits(expected), bits[i]);
                        }
                    }
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void CheckStereo<T>(AudioFrame input, T[] samples, Func<T, double> normalize, MediaBufferAllocator allocator)
        {
            int offset = samples.Length > 8 ? 1 : 0;
            int count = samples.Length - offset;
            float[] other = Enumerable.Range(0, count + 2).Select(i => (float)i / 16).ToArray();
            using AudioFrame right = PcmConversionInput.Frame(allocator, other, AudioSampleFormat.Float32, 1);
            float[] result = new float[2 * count];
            Span<byte> output = MemoryMarshal.AsBytes(result.AsSpan());
            PcmFloatConverter.Interleave(input, offset, right, 2, output, default);
            for (int i = 0; i < count; i++)
            {
                float expected = (float)normalize(samples[i + offset]);
                Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(result[2 * i]));
                Assert.Equal(other[i + 2], result[2 * i + 1]);
            }
            PcmFloatConverter.Interleave(null, 0, input, offset, output, default);
            for (int i = 0; i < count; i++)
            {
                Assert.Equal(0f, result[2 * i]);
                Assert.Equal((float)normalize(samples[i + offset]), result[2 * i + 1]);
            }
        }
    }
}
