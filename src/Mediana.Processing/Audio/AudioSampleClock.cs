// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Processing.Audio
{
    internal class AudioSampleClock
    {
        private readonly MediaTimestamp? origin;
        private readonly MediaTimestamp inputOrigin;
        private readonly MediaTimestamp outputOrigin;
        private readonly bool roundedInputOrigin;
        private readonly int inputStep;
        private readonly int outputStep;
        private readonly int inputRate;

        public AudioSampleClock(MediaTimestamp? origin, int inputRate, int outputRate)
        {
            this.origin = origin;
            this.inputRate = inputRate;
            if (origin is MediaTimestamp timestamp)
            {
                inputOrigin = timestamp.AlignToTickRate(inputRate);
                outputOrigin = inputRate == outputRate ? inputOrigin : timestamp.AlignToTickRate(outputRate);
                roundedInputOrigin = inputOrigin != timestamp;
                inputStep = inputOrigin.TimeBase.Denominator / inputRate;
                outputStep = outputOrigin.TimeBase.Denominator / outputRate;
            }
        }

        public MediaTimestamp? AtOutput(long position)
        {
            if (origin is null)
            {
                return null;
            }
            return AddSamples(outputOrigin, position, outputStep);
        }

        public long PositionAtOrAfter(MediaTimestamp timestamp)
        {
            timestamp.TimeBase.Validate();
            if (origin is null)
            {
                throw new NotSupportedException("Time-based audio selection requires known PCM timestamps.");
            }
            MediaTimestamp first = inputOrigin;
            Int128 difference = (Int128)timestamp.Value * timestamp.TimeBase.Numerator * first.TimeBase.Denominator
                - (Int128)first.Value * first.TimeBase.Numerator * timestamp.TimeBase.Denominator;
            if (difference <= 0)
            {
                return 0;
            }
            Int128 denominator = (Int128)timestamp.TimeBase.Denominator * first.TimeBase.Denominator;
            long whole = checked((long)(difference / denominator) * inputRate);
            Int128 fraction = difference % denominator * inputRate;
            long samples = checked(whole + (long)(fraction / denominator));
            return fraction % denominator == 0 ? samples : checked(samples + 1);
        }

        public void Validate(MediaTimestamp? timestamp, long position)
        {
            if (origin is null)
            {
                if (timestamp is not null)
                {
                    throw new NotSupportedException("PCM timestamps changed from unknown to known.");
                }
                return;
            }
            if (timestamp is not MediaTimestamp actual)
            {
                throw new InvalidDataException($"The PCM timestamp is missing at input sample {position}.");
            }
            MediaTimestamp expected = AddSamples(inputOrigin, position, inputStep);
            if (actual != expected && !(roundedInputOrigin &&
                (position == 0 && actual == origin || expected.Rescale(actual.TimeBase, TimestampRounding.NearestEven) == actual)))
            {
                throw new InvalidDataException($"PCM timestamp discontinuity at input sample {position}: " +
                    $"expected {expected.Value} ticks at {expected.TimeBase.Numerator}/{expected.TimeBase.Denominator} seconds, " +
                    $"received {actual.Value} ticks at {actual.TimeBase.Numerator}/{actual.TimeBase.Denominator} seconds.");
            }
        }

        private static MediaTimestamp AddSamples(MediaTimestamp initial, long position, int step) =>
            new(checked(initial.Value + position * step), initial.TimeBase);

        public long LocateWaveformFrame(MediaTimestamp? timestamp, long position)
        {
            MediaTimestamp? next = AtOutput(position);
            if (timestamp is not MediaTimestamp actual || next is not MediaTimestamp expected)
            {
                Validate(timestamp, position);
                return position;
            }
            if (actual == expected)
            {
                return position;
            }
            Int128 denominator = (Int128)actual.TimeBase.Denominator * expected.TimeBase.Denominator;
            Int128 error = (Int128)actual.Value * actual.TimeBase.Numerator * expected.TimeBase.Denominator
                - (Int128)expected.Value * expected.TimeBase.Numerator * actual.TimeBase.Denominator;
            Int128 magnitude = Int128.Abs(error);
            Int128 sourceTick = (Int128)actual.TimeBase.Numerator * expected.TimeBase.Denominator;
            if (magnitude <= denominator / inputRate || magnitude <= sourceTick)
            {
                return position;
            }
            Int128 nearest = magnitude / denominator * inputRate +
                (magnitude % denominator * inputRate + denominator / 2) / denominator;
            return checked((long)(position + nearest * Int128.Sign(error)));
        }
        internal static int GreatestCommonDivisor(int a, int b)
        {
            while (b != 0)
            {
                (a, b) = (b, a % b);
            }
            return a;
        }

    }
}
