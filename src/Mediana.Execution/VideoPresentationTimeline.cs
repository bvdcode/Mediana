// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Execution
{
    internal static class VideoPresentationTimeline
    {
        internal static int Split(ReadOnlySpan<VideoPresentationUnit> units, long end, TimeBase clock,
            BigInteger targetNumerator, BigInteger targetDenominator, long limit, Span<MediaTimeRange> intervals,
            CancellationToken cancellationToken)
        {
            long first = units[0].Start.Value;
            long total = checked(end - first);
            long start = first;
            int segment = 0;
            long threshold = NextThreshold(0, total, targetNumerator, targetDenominator);
            for (int index = 0; index < units.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long position = units[index].Start.Value;
                long next = index + 1 < units.Length ? units[index + 1].Start.Value : end;
                if (next - position > limit)
                {
                    throw new NotSupportedException("A single presentation interval exceeds the maximum segment duration.");
                }
                long elapsed = checked(position - first);
                if (elapsed < threshold && next - start <= limit) { continue; }
                if (!intervals.IsEmpty) { intervals[segment] = new(new(start, clock), new(position, clock)); }
                segment++;
                start = position;
                threshold = elapsed < threshold
                    ? checked(elapsed + NextThreshold(0, total - elapsed, targetNumerator, targetDenominator))
                    : NextThreshold(elapsed, total, targetNumerator, targetDenominator);
            }
            if (!intervals.IsEmpty) { intervals[segment] = new(new(start, clock), new(end, clock)); }
            return checked(segment + 1);
        }

        private static long NextThreshold(long elapsed, long total, BigInteger targetNumerator, BigInteger targetDenominator)
        {
            BigInteger multiple = elapsed * targetDenominator / targetNumerator + 1;
            BigInteger ticks = (multiple * targetNumerator + targetDenominator - 1) / targetDenominator;
            return ticks >= total ? total : (long)ticks;
        }

        internal static TimeBase IncludeClock(TimeBase clock, VideoPresentationUnit unit)
        {
            clock = TimeBase.Common(clock, unit.Start.ReduceClock().TimeBase);
            return unit.Duration is MediaDuration extent
                ? TimeBase.Common(clock, new MediaTimestamp(extent.Value, extent.TimeBase).ReduceClock().TimeBase) : clock;
        }

        internal static VideoPresentationUnit? Project(VideoPresentationUnit unit, MediaTimeRange? selection,
            MediaTimestamp? following = null)
        {
            if (selection is not MediaTimeRange range) { return unit; }
            if (unit.Start.CompareTo(range.End) >= 0 || range.Duration.Value == 0) { return null; }
            if (unit.Duration is not MediaDuration duration)
            {
                if (unit.Start.CompareTo(range.Start) < 0)
                { throw new NotSupportedException("The leading video presentation interval is unknown."); }
                return unit;
            }
            TimeBase clock = TimeBase.Common(unit.Start.ReduceClock().TimeBase,
                new MediaTimestamp(duration.Value, duration.TimeBase).ReduceClock().TimeBase);
            MediaTimestamp end = new(checked(unit.Start.Rescale(clock, TimestampRounding.TowardZero).Value +
                new MediaTimestamp(duration.Value, duration.TimeBase).Rescale(clock, TimestampRounding.TowardZero).Value), clock);
            if (following is MediaTimestamp next && unit.Start.CompareTo(range.Start) < 0 && next.CompareTo(end) < 0) { end = next; }
            if (end.CompareTo(range.Start) <= 0) { return null; }
            MediaTimestamp start = unit.Start.CompareTo(range.Start) < 0 ? range.Start : unit.Start;
            if (range.End.CompareTo(end) < 0) { end = range.End; }
            MediaTimeRange projected = new(start.ReduceClock(), end.ReduceClock());
            return unit with { Start = projected.Start, Duration = projected.Duration };
        }

        internal static MediaDuration FinalDuration(VideoPresentationUnit last)
        {
            MediaDuration duration = last.Duration ?? throw new NotSupportedException("The final video presentation interval is unknown.");
            if (duration.Value == 0) { throw new InvalidDataException("The final video presentation interval must be positive."); }
            return duration;
        }
    }
}
