// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Execution
{
    /// <summary>Plans presentation-aligned encoding intervals from complete indexed video access units.
    /// Sorts clock metadata in allocator-owned workspace without reading compressed payload or decoding frames.
    /// Cuts follow target multiples from the first presentation timestamp, avoiding cumulative rounding drift.
    /// Every returned interval contains whole presentation units; compressed stream copy needs separate restart validation.
    /// Explicit container presentation ranges clip source display extents before planning.
    /// Readers without IIndexedVideoPresentationReader must expose exactly one displayed unit per indexed packet.</summary>
    public static class VideoSegmentPlanner
    {
        /// <summary>Derives an exact clock from actual indexed timestamps and known presentation durations.
        /// Uses constant workspace without sorting, allocating a frame index or reading media payload.</summary>
        public static TimeBase GetTimeBase(IIndexedPacketTimingReader reader, int streamIndex,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(reader);
            cancellationToken.ThrowIfCancellationRequested();
            EncodedStreamInfo stream = reader.Streams.SingleOrDefault(item => item.StreamIndex == streamIndex)
                ?? throw new ArgumentOutOfRangeException(nameof(streamIndex));
            if (stream.Kind != MediaKind.Video || stream.Format.Boundary != EncodedPacketBoundary.AccessUnit)
            { throw new NotSupportedException("Video clock planning requires indexed complete video access units."); }
            long count = UnitCount(reader, streamIndex);
            if (count <= 0) { throw new InvalidDataException("The video stream contains no indexed presentation units."); }
            MediaTimeRange? selection = (reader as IContainerPresentationReader)?.GetPresentationRange(streamIndex, cancellationToken);
            TimeBase clock = new(1, 1);
            VideoPresentationUnit? last = null;
            VideoPresentationUnit? preceding = null;
            MediaTimestamp? following = null;
            for (long index = 0; index < count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                VideoPresentationUnit unit = Unit(reader, streamIndex, index, cancellationToken);
                if (selection is MediaTimeRange range)
                {
                    if (unit.Start.CompareTo(range.Start) < 0)
                    {
                        if (preceding is null || unit.Start.CompareTo(preceding.Value.Start) > 0) { preceding = unit; }
                        continue;
                    }
                    if (following is null || unit.Start.CompareTo(following.Value) < 0) { following = unit.Start; }
                }
                if (Project(unit, selection) is not VideoPresentationUnit displayed) { continue; }
                clock = IncludeClock(clock, displayed);
                if (last is null || displayed.Start.CompareTo(last.Value.Start) > 0) { last = displayed; }
            }
            if (preceding is VideoPresentationUnit previous && Project(previous, selection, following) is VideoPresentationUnit opening)
            {
                clock = IncludeClock(clock, opening);
                if (last is null) { last = opening; }
            }
            if (last is null) { throw new InvalidDataException("The video presentation range contains no indexed presentation units."); }
            MediaDuration duration = FinalDuration(last.Value);
            return TimeBase.Common(clock, new MediaTimestamp(duration.Value, duration.TimeBase).ReduceClock().TimeBase);
        }

        public static VideoSegmentPlan Create(IIndexedPacketTimingReader reader, int streamIndex,
            MediaDuration targetDuration, MediaBufferAllocator allocator, CancellationToken cancellationToken = default) =>
            Create(reader, streamIndex, targetDuration, null, allocator, cancellationToken);

        /// <summary>Cut before the next whole picture would put a segment beyond the duration limit.</summary>
        public static VideoSegmentPlan Create(IIndexedPacketTimingReader reader, int streamIndex,
            MediaDuration targetDuration, MediaDuration? maximumDuration, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentNullException.ThrowIfNull(allocator);
            targetDuration.TimeBase.Validate();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetDuration.Value);
            cancellationToken.ThrowIfCancellationRequested();
            EncodedStreamInfo stream = reader.Streams.SingleOrDefault(item => item.StreamIndex == streamIndex)
                ?? throw new ArgumentOutOfRangeException(nameof(streamIndex));
            if (stream.Kind != MediaKind.Video || stream.Format.Boundary != EncodedPacketBoundary.AccessUnit)
            {
                throw new NotSupportedException("Video interval planning requires indexed complete video access units.");
            }
            long packetCount = UnitCount(reader, streamIndex);
            if (packetCount <= 0) { throw new InvalidDataException("The video stream contains no indexed presentation units."); }
            int unitBytes = Unsafe.SizeOf<VideoPresentationUnit>();
            if (packetCount > int.MaxValue / unitBytes)
            {
                throw new NotSupportedException("The video presentation index exceeds the maximum managed workspace size.");
            }
            using WritableMediaBuffer workspace = allocator.Allocate(checked((int)packetCount * unitBytes));
            Span<VideoPresentationUnit> units = MemoryMarshal.Cast<byte, VideoPresentationUnit>(workspace.Memory.Span);
            for (int index = 0; index < units.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                units[index] = Unit(reader, streamIndex, index, cancellationToken);
            }
            units.Sort(static (left, right) => left.Start.CompareTo(right.Start));
            cancellationToken.ThrowIfCancellationRequested();
            MediaTimeRange? selection = (reader as IContainerPresentationReader)?.GetPresentationRange(streamIndex, cancellationToken);
            TimeBase clock = new(1, 1);
            int selected = 0;
            for (int index = 0; index < units.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                VideoPresentationUnit unit = units[index];
                MediaTimestamp? following = index + 1 < units.Length ? units[index + 1].Start : null;
                if (selection is MediaTimeRange range && unit.Start.CompareTo(range.Start) < 0 &&
                    following is MediaTimestamp next && next.CompareTo(range.Start) <= 0) { continue; }
                if (Project(unit, selection, following) is not VideoPresentationUnit displayed) { continue; }
                units[selected++] = displayed;
                clock = IncludeClock(clock, displayed);
            }
            if (selected == 0) { throw new InvalidDataException("The video presentation range contains no indexed presentation units."); }
            units = units[..selected];
            VideoPresentationUnit last = units[^1];
            MediaDuration length = FinalDuration(last);
            clock = TimeBase.Common(clock, new MediaTimestamp(length.Value, length.TimeBase).ReduceClock().TimeBase);
            long shortest = long.MaxValue;
            for (int index = 0; index < units.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                units[index] = units[index] with { Start = units[index].Start.Rescale(clock, TimestampRounding.TowardZero) };
                if (index > 0 && units[index].Start.Value <= units[index - 1].Start.Value)
                {
                    throw new InvalidDataException("Video interval planning requires distinct presentation timestamps.");
                }
                if (index > 0)
                {
                    shortest = Math.Min(shortest, checked(units[index].Start.Value - units[index - 1].Start.Value));
                }
            }
            long first = units[0].Start.Value;
            long finalLength = new MediaTimestamp(length.Value, length.TimeBase).Rescale(clock, TimestampRounding.TowardZero).Value;
            long end = checked(units[^1].Start.Value + finalLength);
            long total = checked(end - first);
            BigInteger targetNumerator = (BigInteger)targetDuration.Value * targetDuration.TimeBase.Numerator * clock.Denominator;
            BigInteger targetDenominator = (BigInteger)targetDuration.TimeBase.Denominator * clock.Numerator;
            long limit = long.MaxValue;
            if (maximumDuration is MediaDuration maximum)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum.Value);
                MediaTimestamp bound = new(maximum.Value, maximum.TimeBase);
                if (bound.CompareTo(new(total, clock)) < 0)
                {
                    limit = bound.Rescale(clock, TimestampRounding.Floor).Value;
                }
            }
            int count = Split(units, end, clock, targetNumerator, targetDenominator, limit, [], cancellationToken);
            using WritableMediaBuffer output = allocator.Allocate(checked(count * Unsafe.SizeOf<MediaTimeRange>()));
            Span<MediaTimeRange> intervals = MemoryMarshal.Cast<byte, MediaTimeRange>(output.Memory.Span);
            Split(units, end, clock, targetNumerator, targetDenominator, limit, intervals, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            using MediaBuffer buffer = output.Publish();
            long period = units.Length == 1 ? finalLength : shortest;
            return new(buffer, count, new FrameRate(clock.Denominator, (Int128)period * clock.Numerator));
        }

        private static int Split(ReadOnlySpan<VideoPresentationUnit> units, long end, TimeBase clock,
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

        private static TimeBase IncludeClock(TimeBase clock, VideoPresentationUnit unit)
        {
            clock = TimeBase.Common(clock, unit.Start.ReduceClock().TimeBase);
            return unit.Duration is MediaDuration extent
                ? TimeBase.Common(clock, new MediaTimestamp(extent.Value, extent.TimeBase).ReduceClock().TimeBase) : clock;
        }

        private static VideoPresentationUnit? Project(VideoPresentationUnit unit, MediaTimeRange? selection,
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

        private static MediaDuration FinalDuration(VideoPresentationUnit last)
        {
            MediaDuration duration = last.Duration ?? throw new NotSupportedException("The final video presentation interval is unknown.");
            if (duration.Value == 0) { throw new InvalidDataException("The final video presentation interval must be positive."); }
            return duration;
        }

        private static long UnitCount(IIndexedPacketTimingReader reader, int streamIndex) =>
            reader is IIndexedVideoPresentationReader presentation ? presentation.GetPresentationUnitCount(streamIndex)
                : reader.GetPacketCount(streamIndex);

        private static VideoPresentationUnit Unit(IIndexedPacketTimingReader reader, int streamIndex, long index,
            CancellationToken token)
        {
            if (reader is IIndexedVideoPresentationReader presentation)
            {
                ContainerVideoPresentationUnit unit = presentation.GetPresentationUnit(streamIndex, index, token);
                if (unit.PacketIndex < 0 || unit.PacketIndex >= reader.GetPacketCount(streamIndex) || unit.OutputOrdinal < 0)
                { throw new InvalidDataException("The video presentation index refers to an invalid coded packet or output ordinal."); }
                return new(unit.PresentationTime ?? throw new NotSupportedException("Video planning requires every indexed presentation timestamp."),
                    unit.Duration, unit.PacketIndex);
            }
            ContainerPacketTiming timing = reader.GetPacketTiming(streamIndex, index, token);
            return new(timing.PresentationTime ?? throw new NotSupportedException("Video planning requires every indexed presentation timestamp."),
                reader is IIndexedPresentationTimingReader durations ? durations.GetPresentationDuration(streamIndex, index, token) : timing.Duration, index);
        }
    }
}
