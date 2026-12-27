// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana
{
    internal static class IndexedVideoGroupPlanner
    {
        public static async ValueTask<IndexedVideoDecodeGroup[]?> TryOpenAsync(MediaTrackInput input, int track,
            IRandomAccessInspector inspector, MediaTimeRange window, MediaTimeRange declared, TimeSpan cadence,
            int maximumGroups, CancellationToken token)
        {
            if (input.Reader is not IIndexedPacketTimingReader reader ||
                input.Reader is not IIndexedPresentationTimingReader presentation || input.IndexedReadGate is null)
            {
                return null;
            }
            IndexedPacketReader packets = new(reader, track, input.IndexedReadGate);
            MediaReadBudget budget = input.Budget;
            List<(long Packet, MediaTimestamp Time)>? boundaries = FindBoundaries(reader, presentation, track,
                packets.Count, window, declared, cadence, token);
            if (boundaries is null)
            {
                return null;
            }
            int groupCount = boundaries.Count - 1;
            int workers = Math.Min(groupCount, maximumGroups);
            List<IndexedVideoDecodeGroup> groups = new(workers);
            bool accepted = false;
            try
            {
                accepted = await TryCreateGroupsAsync(groups, boundaries, workers, packets, budget, inspector, token).ConfigureAwait(false);
                return accepted ? groups.ToArray() : null;
            }
            finally
            {
                if (!accepted)
                {
                    MediaResourceCleanup.DisposeAll(groups);
                }
            }
        }

        private static async ValueTask<bool> TryCreateGroupsAsync(List<IndexedVideoDecodeGroup> groups,
            IReadOnlyList<(long Packet, MediaTimestamp Time)> boundaries, int workers, IndexedPacketReader packets,
            MediaReadBudget budget, IRandomAccessInspector inspector, CancellationToken token)
        {
            int groupCount = boundaries.Count - 1;
            for (int index = 0; index < workers; index++)
            {
                int start = (int)((long)index * groupCount / workers);
                int end = (int)((long)(index + 1) * groupCount / workers);
                (long packetIndex, MediaTimestamp time) = boundaries[start];
                (long endIndex, MediaTimestamp stop) = boundaries[end];
                using MediaPacket? opening = await ReadAccessPointAsync(packets, budget, inspector, packetIndex, time, token).ConfigureAwait(false);
                if (opening is null)
                {
                    return false;
                }
                groups.Add(new(packets, budget, opening.Retain(), packetIndex, endIndex, start, new(time, stop)));
            }
            (long finalIndex, MediaTimestamp finalTime) = boundaries[^1];
            if (finalIndex < packets.Count)
            {
                using MediaPacket? closing = await ReadAccessPointAsync(packets, budget, inspector, finalIndex, finalTime, token).ConfigureAwait(false);
                if (closing is null)
                {
                    return false;
                }
            }
            return true;
        }

        private static List<(long Packet, MediaTimestamp Time)>? FindBoundaries(IIndexedPacketTimingReader reader,
            IIndexedPresentationTimingReader presentation, int track, long count, MediaTimeRange window,
            MediaTimeRange declared, TimeSpan cadence, CancellationToken token)
        {
            long? first = FindExact(reader, track, window.Start, count, token);
            long? end = window.End == declared.End ? count : FindExact(reader, track, window.End, count, token);
            if (first is not long from || end is not long to || from >= to)
            {
                return null;
            }
            List<(long Packet, MediaTimestamp Time)> boundaries = [(from, window.Start)];
            MediaTimestamp greatest = window.Start;
            long latest = from;
            for (long index = from; index < to; index++)
            {
                token.ThrowIfCancellationRequested();
                ContainerPacketTiming timing = reader.GetPacketTiming(track, index, token);
                if (timing.PresentationTime is not MediaTimestamp pts || pts.CompareTo(window.End) >= 0 ||
                    pts.CompareTo(boundaries[^1].Time) < 0)
                {
                    return null;
                }
                if (index > from && timing.IsKeyFrame == true)
                {
                    int comparison = CompareDuration(boundaries[^1].Time, pts, cadence);
                    if (comparison > 0)
                    {
                        return null;
                    }
                    if (comparison == 0)
                    {
                        if (!EndsAt(presentation, track, latest, greatest, pts, token))
                        {
                            return null;
                        }
                        boundaries.Add((index, pts));
                        latest = index;
                        greatest = pts;
                        continue;
                    }
                }
                if (pts.CompareTo(greatest) > 0)
                {
                    greatest = pts;
                    latest = index;
                }
            }
            if (boundaries.Count < 2 || CompareDuration(boundaries[^1].Time, window.End, cadence) > 0 ||
                !EndsAt(presentation, track, latest, greatest, window.End, token) ||
                !IsolatedWindow(reader, track, from, to, count, window, token))
            {
                return null;
            }
            boundaries.Add((to, window.End));
            return boundaries;
        }

        private static async ValueTask<MediaPacket?> ReadAccessPointAsync(IndexedPacketReader reader,
            MediaReadBudget budget, IRandomAccessInspector inspector, long index, MediaTimestamp time, CancellationToken token)
        {
            budget.CountPacketRead();
            using MediaPacket packet = await reader.ReadPacketAtAsync(index, token).ConfigureAwait(false);
            return packet.PresentationTime == time && inspector.IsRandomAccess(packet, token) ? packet.Retain() : null;
        }

        private static long? FindExact(IIndexedPacketTimingReader reader, int track, MediaTimestamp time, long before,
            CancellationToken token)
        {
            ContainerSeekPoint? point = reader.FindSeekPoint(track, time, before, token);
            return point is ContainerSeekPoint found && found.PresentationTime == time ? found.PacketIndex : null;
        }

        private static int CompareDuration(MediaTimestamp start, MediaTimestamp end, TimeSpan cadence)
        {
            MediaDuration duration = new MediaTimeRange(start, end).Duration;
            Int128 elapsed = (Int128)duration.Value * duration.TimeBase.Numerator * TimeSpan.TicksPerSecond;
            Int128 expected = (Int128)cadence.Ticks * duration.TimeBase.Denominator;
            return elapsed.CompareTo(expected);
        }

        private static bool EndsAt(IIndexedPresentationTimingReader reader, int track, long latest,
            MediaTimestamp pts, MediaTimestamp end, CancellationToken token)
        {
            if (end.CompareTo(pts) <= 0 ||
                reader.GetPresentationDuration(track, latest, token) is not MediaDuration duration)
            {
                return false;
            }
            MediaDuration expected = new MediaTimeRange(pts, end).Duration;
            return new MediaTimestamp(duration.Value, duration.TimeBase) == new MediaTimestamp(expected.Value, expected.TimeBase);
        }

        private static bool IsolatedWindow(IIndexedPacketTimingReader reader, int track, long from, long to, long count,
            MediaTimeRange window, CancellationToken token)
        {
            if (from > 0)
            {
                long preceding = reader.FindSeekPoint(track, window.Start, from, token)?.PacketIndex ?? 0;
                for (long index = preceding; index < from; index++)
                {
                    if (reader.GetPacketTiming(track, index, token).PresentationTime is not MediaTimestamp time ||
                        time.CompareTo(window.Start) >= 0)
                    {
                        return false;
                    }
                }
            }
            for (long index = to; index < count; index++)
            {
                ContainerPacketTiming timing = reader.GetPacketTiming(track, index, token);
                if (timing.PresentationTime is not MediaTimestamp time || time.CompareTo(window.End) < 0)
                {
                    return false;
                }
                if (index > to && timing.IsKeyFrame == true)
                {
                    break;
                }
            }
            return true;
        }
    }
}
