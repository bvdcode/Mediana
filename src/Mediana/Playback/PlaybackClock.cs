// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana
{
    internal static class PlaybackClock
    {
        internal static MediaTimestamp? Earliest(MediaTimestamp? left, MediaTimestamp? right)
        {
            if (left is null) { return right; }
            if (right is null) { return left; }
            return left.Value.CompareTo(right.Value) <= 0 ? left : right;
        }

        public static TimeSpan At(MediaTimestamp timestamp) =>
            TimeSpan.FromTicks(timestamp.Rescale(TimeBase.TimeSpanTicks, TimestampRounding.NearestEven).Value);

        /// <summary>Last stream tick mapped to this playback time by nearest-even rounding.
        /// Between stream ticks, retain the requested time so a future restart cannot be selected.</summary>
        public static MediaTimestamp RestartBoundary(TimeSpan time, TimeBase clock)
        {
            Int128 midpoint = (2 * (Int128)time.Ticks + 1) * clock.Denominator;
            if ((time.Ticks & 1) != 0)
            {
                midpoint--;
            }
            long scale = 2 * TimeSpan.TicksPerSecond * clock.Numerator;
            Int128 last = midpoint / scale;
            if (midpoint % scale < 0)
            {
                last--;
            }
            MediaTimestamp requested = new(time.Ticks, TimeBase.TimeSpanTicks);
            if (last < long.MinValue || last > long.MaxValue)
            {
                return requested;
            }
            MediaTimestamp candidate = new((long)last, clock);
            return candidate.CompareTo(requested) > 0 ? candidate : requested;
        }

        public static MediaTimestamp Add(MediaTimestamp start, MediaDuration duration) =>
            Shift(start, new(duration.Value, duration.TimeBase));

        public static MediaTimestamp Subtract(MediaTimestamp start, MediaDuration duration) =>
            Shift(start, new(-duration.Value, duration.TimeBase));

        private static MediaTimestamp Shift(MediaTimestamp start, MediaTimestamp displacement)
        {
            if (displacement.Value == 0)
            {
                return start;
            }
            if (start.TimeBase == displacement.TimeBase)
            {
                return new(checked(start.Value + displacement.Value), start.TimeBase);
            }
            MediaTimestamp offset = displacement.ReduceClock();
            MediaTimestamp aligned = start.AlignToTickRate(offset.TimeBase.Denominator);
            long delta = offset.Rescale(aligned.TimeBase, TimestampRounding.TowardZero).Value;
            return new(checked(aligned.Value + delta), aligned.TimeBase);
        }
    }
}
