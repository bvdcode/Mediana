// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;

namespace Mediana.Containers.Matroska
{
    /// <summary>Allocator-owned displayed-picture metadata. Implicit display extents reach the next visible PTS.
    /// Explicit BlockDuration preserves breaks. The decode clock for copy is independent of stored packet timestamps.</summary>
    internal class MatroskaPresentationIndex : IDisposable
    {
        private readonly WritableMediaBuffer?[] storage;
        private readonly WritableMediaBuffer?[] decodeTimes;
        private readonly int[] counts;
        private readonly bool[] recoveredCadence;

        private MatroskaPresentationIndex(int tracks)
        {
            storage = new WritableMediaBuffer?[tracks];
            decodeTimes = new WritableMediaBuffer?[tracks];
            counts = new int[tracks];
            recoveredCadence = new bool[tracks];
        }

        public static MatroskaPresentationIndex Create(MatroskaPacketIndex index, MatroskaPacketSource packets,
            IReadOnlyList<MatroskaCodecConfiguration> configurations, CancellationToken token)
        {
            MatroskaPresentationIndex result = new(configurations.Count);
            bool success = false;
            try
            {
                for (int stream = 0; stream < configurations.Count; stream++)
                {
                    EncodedStreamInfo configuration = configurations[stream].Stream;
                    if (configuration.Kind != MediaKind.Video) { continue; }
                    long packetCount = index.GetPacketCount(stream);
                    if (packetCount == 0) { continue; }
                    int entryBytes = Unsafe.SizeOf<ContainerVideoPresentationUnit>();
                    if (packetCount > int.MaxValue / entryBytes)
                    { throw new NotSupportedException("The Matroska presentation index exceeds the maximum managed workspace size."); }
                    result.storage[stream] = index.AllocatePacketMetadataStorage(checked((int)packetCount * entryBytes));
                    MatroskaIndexTable<long> hidden = index.GetHiddenPackets(stream);
                    int hiddenCursor = 0;
                    MediaTimestamp? previous = null;
                    bool reordered = false;
                    for (long packet = 0; packet < packetCount; packet++)
                    {
                        token.ThrowIfCancellationRequested();
                        if (hiddenCursor < hidden.Count && hidden.Get(hiddenCursor) == packet)
                        {
                            hiddenCursor++;
                            continue;
                        }
                        MatroskaPacketTiming timing = packets.GetTiming(index.Locate(stream, packet), packet);
                        reordered |= Nullable.Compare(previous, timing.PresentationTime) > 0;
                        previous = timing.PresentationTime;
                        result.Units(stream)[result.counts[stream]++] = new(packet, 0, timing.PresentationTime, timing.Duration);
                    }
                    result.ResolveDurations(stream, index, packets, reordered, configuration.Format == StreamFormats.Avc &&
                        result.counts[stream] == packetCount, token);
                }
                success = true;
                return result;
            }
            finally
            {
                if (!success) { result.Dispose(); }
            }
        }

        private void ResolveDurations(int stream, MatroskaPacketIndex index, MatroskaPacketSource packets,
            bool reordered, bool completeAvcPictures, CancellationToken token)
        {
            Span<ContainerVideoPresentationUnit> units = Units(stream)[..counts[stream]];
            if (reordered)
            {
                units.Sort(static (left, right) => Nullable.Compare(left.PresentationTime, right.PresentationTime));
            }
            TimeBase clock = MatroskaTrackClock.TimeBase;
            MediaTimestamp origin = units.IsEmpty ? default : units[0].PresentationTime.GetValueOrDefault();
            MediaDuration period = packets.GetDefaultFrameDuration(stream).GetValueOrDefault();
            long step = period.Value;
            long next = origin.Value;
            bool regular = units.Length >= 2 && units.Length == index.GetPacketCount(stream) && step > 0 &&
                origin.TimeBase == clock && period.TimeBase == clock && (Int128)next + (Int128)step * units.Length <= long.MaxValue;
            bool changed = false;
            int decodeLead = 0;
            for (int position = 0; position < units.Length; position++)
            {
                token.ThrowIfCancellationRequested();
                ContainerVideoPresentationUnit unit = units[position];
                if (completeAvcPictures)
                {
                    // Shifting the display clock by this displacement keeps each DTS at or before its PTS.
                    decodeLead = Math.Max(decodeLead, checked((int)unit.PacketIndex) - position);
                }
                MediaDuration? duration = index.HasBlockDurations
                    ? packets.GetExplicitPresentationDuration(index.Locate(stream, unit.PacketIndex)) : null;
                if (regular)
                {
                    if (unit.PresentationTime is MediaTimestamp actual &&
                        MatchesCadence(packets, stream, units, position, actual, duration, next, next + step))
                    {
                        changed |= actual.Value != next || duration is MediaDuration explicitDuration && explicitDuration != period;
                        next += step;
                    }
                    else
                    {
                        regular = false;
                    }
                }
                if (position + 1 < units.Length &&
                    unit.PresentationTime is MediaTimestamp start && units[position + 1].PresentationTime is MediaTimestamp end)
                {
                    if (end.Value <= start.Value)
                    {
                        throw new InvalidDataException("Matroska displayed pictures require distinct presentation timestamps.");
                    }
                    duration ??= new MediaDuration(checked(end.Value - start.Value), clock);
                }
                units[position] = unit with { Duration = duration ?? unit.Duration };
            }
            if (regular && changed)
            {
                RestoreCadence(units, origin, period, token);
                recoveredCadence[stream] = true;
            }
            if (completeAvcPictures)
            {
                BuildDecodeClock(stream, index, units, decodeLead, token);
            }
            if (reordered)
            {
                units.Sort(static (left, right) => left.PacketIndex.CompareTo(right.PacketIndex));
            }
        }

        private static bool MatchesCadence(MatroskaPacketSource packets, int stream, ReadOnlySpan<ContainerVideoPresentationUnit> units,
            int position, MediaTimestamp actual, MediaDuration? duration, long start, long end)
        {
            if (duration is not MediaDuration declared)
            {
                return packets.MatchesTimestampPrecision(stream, actual, new(start, MatroskaTrackClock.TimeBase));
            }
            if (!packets.MatchesRoundedInterval(stream, actual, declared, start, end)) { return false; }
            if (position + 1 == units.Length) { return true; }
            MediaTimestamp? following = units[position + 1].PresentationTime;
            return following is MediaTimestamp next && next.TimeBase == actual.TimeBase && next.Value == (Int128)actual.Value + declared.Value;
        }

        private static void RestoreCadence(Span<ContainerVideoPresentationUnit> units, MediaTimestamp origin,
            MediaDuration period, CancellationToken token)
        {
            long next = origin.Value;
            for (int position = 0; position < units.Length; position++)
            {
                token.ThrowIfCancellationRequested();
                units[position] = units[position] with
                {
                    PresentationTime = new MediaTimestamp(next, origin.TimeBase),
                    Duration = period
                };
                next += period.Value;
            }
        }

        private void BuildDecodeClock(int stream, MatroskaPacketIndex index, ReadOnlySpan<ContainerVideoPresentationUnit> displayOrder,
            int decodeLead, CancellationToken token)
        {
            WritableMediaBuffer buffer = index.AllocatePacketMetadataStorage(checked(displayOrder.Length * sizeof(long)));
            decodeTimes[stream] = buffer;
            Span<long> output = MemoryMarshal.Cast<byte, long>(buffer.Span);
            long origin = displayOrder[0].PresentationTime!.Value.Value;
            Int128 step = decodeLead == 0 ? 0 : (Int128)displayOrder[1].PresentationTime!.Value.Value - origin;
            for (int packet = 0; packet < output.Length; packet++)
            {
                token.ThrowIfCancellationRequested();
                int display = packet - decodeLead;
                output[packet] = display >= 0 ? displayOrder[display].PresentationTime!.Value.Value : checked((long)(origin + display * step));
            }
        }

        public MediaTimestamp? GetDecodeTime(int stream, long packet) => decodeTimes[stream] is WritableMediaBuffer buffer
            ? new MediaTimestamp(MemoryMarshal.Cast<byte, long>(buffer.Span)[checked((int)packet)], MatroskaTrackClock.TimeBase) : null;

        public int GetCount(int stream)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(stream);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(stream, counts.Length);
            return counts[stream];
        }

        public ContainerVideoPresentationUnit GetUnit(int stream, long unit)
        {
            int count = GetCount(stream);
            ArgumentOutOfRangeException.ThrowIfNegative(unit);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(unit, count);
            return Units(stream)[(int)unit];
        }

        public bool HasRecoveredCadence(int stream) => recoveredCadence[stream];

        public MediaTimestamp? GetCadenceTime(int stream, long packet) => Units(stream)[checked((int)packet)].PresentationTime;

        public MediaDuration? GetDuration(int stream, long packet) => FindPacket(stream, packet).Duration;

        private ContainerVideoPresentationUnit FindPacket(int stream, long packet)
        {
            int low = 0, high = GetCount(stream);
            Span<ContainerVideoPresentationUnit> units = Units(stream);
            if ((ulong)packet < (uint)high && units[(int)packet].PacketIndex == packet)
            {
                return units[(int)packet];
            }
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (units[middle].PacketIndex < packet) { low = middle + 1; }
                else { high = middle; }
            }
            return low < counts[stream] && units[low].PacketIndex == packet ? units[low] : default;
        }

        private Span<ContainerVideoPresentationUnit> Units(int stream) => storage[stream] is WritableMediaBuffer buffer
            ? MemoryMarshal.Cast<byte, ContainerVideoPresentationUnit>(buffer.Memory.Span) : Span<ContainerVideoPresentationUnit>.Empty;

        public void Dispose()
        {
            foreach (WritableMediaBuffer? buffer in decodeTimes) { buffer?.Dispose(); }
            foreach (WritableMediaBuffer? buffer in storage) { buffer?.Dispose(); }
        }
    }
}
