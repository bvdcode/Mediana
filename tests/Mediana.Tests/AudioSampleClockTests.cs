// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;
using Mediana.Processing.Audio;

namespace Mediana.Tests
{
    public class AudioSampleClockTests
    {
        [Theory]
        [InlineData(48000, 0)]
        [InlineData(48000, 123000000)]
        [InlineData(48000, -123000000)]
        [InlineData(44100, 0)]
        [InlineData(44100, 123000000)]
        [InlineData(44100, -123000000)]
        public void NanosecondOriginsKeepExactInputAndOutputSamplePositions(int rate, long nanoseconds)
        {
            MediaTimestamp origin = new(nanoseconds, new(1, 1000000000));
            AudioSampleClock clock = new(origin, rate, 400);
            TimeBase exact = TimeBase.Common(new(1, 1000), new(1, rate), new(1, 400));
            long start = origin.Rescale(exact, TimestampRounding.TowardZero).Value;
            foreach (long samples in new long[] { 0, 1, 512, 123456789 })
            {
                MediaTimestamp input = new(start + samples * (exact.Denominator / rate), exact);
                clock.Validate(input, samples);
                Assert.Equal(samples, clock.PositionAtOrAfter(input));
                Assert.Equal(new MediaTimestamp(start + samples * (exact.Denominator / 400), exact), clock.AtOutput(samples));
                Assert.Throws<InvalidDataException>(() => clock.Validate(new(input.Value + exact.Denominator / rate, exact), samples));
            }
        }

        [Theory]
        [InlineData(44100, 48000)]
        [InlineData(48000, 400)]
        [InlineData(56000, 44100)]
        [InlineData(96000, 56000)]
        public void FractionalSampleOriginsUseRepresentableClocksWithoutDrift(int inputRate, int outputRate)
        {
            TimeBase nanoseconds = new(1, 1_000_000_000);
            MediaTimestamp origin = new(-333333, nanoseconds);
            AudioSampleClock clock = new(origin, inputRate, outputRate);
            clock.Validate(origin, 0);
            MediaTimestamp start = clock.AtOutput(0)!.Value;
            Int128 shift = (Int128)start.Value * nanoseconds.Denominator - (Int128)origin.Value * start.TimeBase.Denominator;
            Assert.True(Int128.Abs(shift) * 2 <= nanoseconds.Denominator);
            MediaTimestamp inputStart = origin.AlignToTickRate(inputRate);
            int inputStep = inputStart.TimeBase.Denominator / inputRate;
            foreach (long samples in new long[] { 1024, 1024000, 102400000 })
            {
                MediaTimestamp input = new(inputStart.Value + samples * inputStep, inputStart.TimeBase);
                clock.Validate(input, samples);
                clock.Validate(input.Rescale(nanoseconds, TimestampRounding.NearestEven), samples);
                Assert.Equal(samples, clock.PositionAtOrAfter(input));
                MediaTimestamp output = clock.AtOutput(samples)!.Value;
                Assert.Equal((Int128)samples * output.TimeBase.Denominator, (Int128)(output.Value - start.Value) * outputRate);
                Assert.Throws<InvalidDataException>(() => clock.Validate(new(input.Value + inputStep, input.TimeBase), samples));
            }
        }
    }
}
