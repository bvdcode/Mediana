// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core.Timing;

namespace Mediana.Containers.Matroska
{
    /// <summary>Maps native block clocks to nearest-even nanoseconds without floating-point timestamp arithmetic.
    /// An offset represents known contiguous decoded time after the first frame of a block.</summary>
    internal class MatroskaTrackClock
    {
        private const long NanosecondsPerSecond = 1000000000;
        private readonly ulong segmentScale;
        private readonly ulong codecDelay;
        private readonly bool unitTrackScale;
        private readonly BigInteger trackTickNumerator;
        private readonly BigInteger trackTickDenominator;

        public MatroskaTrackClock(ulong timestampScale, MatroskaTrackTiming timing)
        {
            ArgumentOutOfRangeException.ThrowIfZero(timestampScale);
            if (!double.IsFinite(timing.TimestampScale) || timing.TimestampScale <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(timing));
            }
            segmentScale = timestampScale;
            codecDelay = timing.CodecDelayNanoseconds;
            unitTrackScale = timing.TimestampScale == 1;
            (trackTickNumerator, trackTickDenominator) = unitTrackScale
                ? (timestampScale, BigInteger.One) : ScaleFloat(timing.TimestampScale, timestampScale);
        }

        public static MediaDuration GetSegmentDuration(double ticks, ulong timestampScale)
        {
            ArgumentOutOfRangeException.ThrowIfZero(timestampScale);
            if (!double.IsFinite(ticks) || ticks <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(ticks));
            }
            if (ticks < (double)long.MaxValue && double.IsInteger(ticks))
            {
                UInt128 whole = (UInt128)(ulong)ticks * timestampScale;
                if (whole > long.MaxValue)
                {
                    throw OutOfRange();
                }
                return new((long)whole, TimeBase);
            }
            (BigInteger numerator, BigInteger denominator) = ScaleFloat(ticks, timestampScale);
            return new(Round(numerator, denominator), TimeBase);
        }

        private static (BigInteger Numerator, BigInteger Denominator) ScaleFloat(double value, ulong timestampScale)
        {
            ulong bits = BitConverter.DoubleToUInt64Bits(value);
            int exponent = (int)(bits >> 52);
            ulong significand = bits & ((1UL << 52) - 1);
            int shift;
            if (exponent == 0)
            {
                shift = -1074;
            }
            else
            {
                significand |= 1UL << 52;
                shift = exponent - 1075;
            }
            BigInteger numerator = (BigInteger)significand * timestampScale;
            BigInteger denominator = BigInteger.One;
            if (shift >= 0)
            {
                numerator <<= shift;
            }
            else
            {
                denominator <<= -shift;
            }
            BigInteger divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
            return (numerator / divisor, denominator / divisor);
        }

        public static TimeBase TimeBase { get; } = new(1, (int)NanosecondsPerSecond);

        public bool MatchesTimestampPrecision(MediaTimestamp actual, MediaTimestamp expected)
        {
            if (unitTrackScale && actual.TimeBase == TimeBase)
            {
                Int128 error = (Int128)actual.Value * expected.TimeBase.Denominator
                    - (Int128)expected.Value * expected.TimeBase.Numerator * NanosecondsPerSecond;
                return Int128.Abs(error) <= (Int128)segmentScale * expected.TimeBase.Denominator;
            }
            BigInteger difference = BigInteger.Abs((BigInteger)actual.Value * actual.TimeBase.Numerator * expected.TimeBase.Denominator
                - (BigInteger)expected.Value * expected.TimeBase.Numerator * actual.TimeBase.Denominator);
            BigInteger denominator = (BigInteger)actual.TimeBase.Denominator * expected.TimeBase.Denominator;
            return difference * NanosecondsPerSecond * trackTickDenominator <= denominator * trackTickNumerator;
        }

        public bool MatchesRoundedInterval(MediaTimestamp actual, MediaDuration duration, long start, long end)
        {
            if (!unitTrackScale || codecDelay != 0 || actual.TimeBase != TimeBase || duration.TimeBase != TimeBase)
            {
                return false;
            }
            return IsNearestTick(actual.Value, start) && IsNearestTick((Int128)actual.Value + duration.Value, end);
        }

        private bool IsNearestTick(Int128 recorded, long expected)
        {
            Int128 twiceError = Int128.Abs(recorded - expected) * 2;
            return twiceError < segmentScale || twiceError == segmentScale && (recorded / segmentScale & 1) == 0;
        }

        public MediaTimestamp GetPresentationTime(ulong clusterTimestamp, short relativeTimestamp,
            MediaDuration? contiguousOffset = null)
        {
            contiguousOffset?.TimeBase.Validate();
            if (unitTrackScale)
            {
                Int128 ticks = (Int128)clusterTimestamp + relativeTimestamp;
                if (ticks > long.MaxValue && ticks > Int128.MaxValue / segmentScale)
                {
                    throw OutOfRange();
                }
                Int128 whole = ticks * segmentScale - codecDelay;
                if (whole > long.MaxValue)
                {
                    throw OutOfRange();
                }
                if (contiguousOffset is not MediaDuration offset)
                {
                    if (whole < long.MinValue) { throw OutOfRange(); }
                    return new((long)whole, TimeBase);
                }
                Int128 denominator = offset.TimeBase.Denominator;
                Int128 numerator = whole * denominator + (Int128)offset.Value * offset.TimeBase.Numerator * NanosecondsPerSecond;
                return new(Round(numerator, denominator), TimeBase);
            }
            BigInteger wholeNs = (BigInteger)clusterTimestamp * segmentScale - codecDelay;
            BigInteger scaled = wholeNs * trackTickDenominator + relativeTimestamp * trackTickNumerator;
            BigInteger divisor = trackTickDenominator;
            if (contiguousOffset is MediaDuration duration)
            {
                scaled = scaled * duration.TimeBase.Denominator +
                    (BigInteger)duration.Value * duration.TimeBase.Numerator * NanosecondsPerSecond * divisor;
                divisor *= duration.TimeBase.Denominator;
            }
            return new(Round(scaled, divisor), TimeBase);
        }

        public MediaDuration GetTrackDuration(ulong ticks)
        {
            if (unitTrackScale)
            {
                if (ticks > (ulong)long.MaxValue / segmentScale)
                {
                    throw OutOfRange();
                }
                return new((long)(ticks * segmentScale), TimeBase);
            }
            return new(Round(ticks * trackTickNumerator, trackTickDenominator), TimeBase);
        }

        private static long Round<T>(T numerator, T denominator) where T : IBinaryInteger<T>
        {
            T quotient = numerator / denominator;
            T remainder = T.Abs(numerator % denominator) * T.CreateChecked(2);
            if (remainder > denominator || (remainder == denominator && !T.IsEvenInteger(quotient)))
            {
                quotient += T.CreateChecked(T.Sign(numerator));
            }
            if (quotient < T.CreateChecked(long.MinValue) || quotient > T.CreateChecked(long.MaxValue))
            {
                throw OutOfRange();
            }
            return long.CreateChecked(quotient);
        }

        private static NotSupportedException OutOfRange() => new("The Matroska timestamp exceeds the supported nanosecond range.");
    }
}
