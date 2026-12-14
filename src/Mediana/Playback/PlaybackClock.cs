// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana
{
    internal static class PlaybackClock
    {
        public static TimeSpan At(MediaTimestamp timestamp) =>
            TimeSpan.FromTicks(timestamp.Rescale(TimeBase.TimeSpanTicks, TimestampRounding.NearestEven).Value);

        public static MediaTimestamp Add(MediaTimestamp start, MediaDuration duration)
        {
            if (duration.Value == 0)
            {
                return start;
            }
            MediaTimestamp offset = new MediaTimestamp(duration.Value, duration.TimeBase).ReduceClock();
            MediaTimestamp aligned = start.AlignToTickRate(offset.TimeBase.Denominator);
            long delta = offset.Rescale(aligned.TimeBase, TimestampRounding.TowardZero).Value;
            return new(checked(aligned.Value + delta), aligned.TimeBase);
        }
    }
}
