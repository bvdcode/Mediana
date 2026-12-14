// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.MpegTs
{
    internal class MpegFramedTimeline(TimeBase clock, long origin)
    {
        private long next = origin;
        private long earliest = long.MaxValue;
        private long latest = long.MinValue;

        public MediaTimeRange Presentation => new(new(earliest, clock), new(latest, clock));

        public static long Ticks(MediaDuration duration, TimeBase clock) =>
            new MediaTimestamp(duration.Value, duration.TimeBase).Rescale(clock, TimestampRounding.TowardZero).Value;

        public MediaTimestamp Add(MediaDuration duration, MediaTimestamp? mark)
        {
            MediaTimestamp timestamp = AtExpectedOrMarked(mark);
            next = checked(timestamp.Value + Ticks(duration, clock));
            earliest = Math.Min(earliest, timestamp.Value);
            latest = Math.Max(latest, next);
            return timestamp;
        }

        private MediaTimestamp AtExpectedOrMarked(MediaTimestamp? mark)
        {
            MediaTimestamp timestamp = new(next, clock);
            if (mark is not MediaTimestamp actual) { return timestamp; }
            TimeBase original = actual.TimeBase;
            if (timestamp.Rescale(original, TimestampRounding.Floor) == actual ||
                timestamp.Rescale(original, TimestampRounding.Ceiling) == actual)
            {
                return timestamp;
            }
            return actual.Rescale(clock, TimestampRounding.NearestEven);
        }
    }
}
