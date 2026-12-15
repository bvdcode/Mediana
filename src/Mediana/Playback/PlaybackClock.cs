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
