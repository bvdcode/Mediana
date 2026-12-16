// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Accumulates a conservative size bound for one TS program or indexed segment.
    /// Supply each selected access unit once, in any order. No payload reads or output buffers are required.
    /// The bound includes worst-case in-band parameter rewrites and allows every AVC unit to be an IDR.
    /// It does not validate media or guarantee that the writer will accept the input.</summary>
    public class MpegTsSizeEstimator
    {
        private const int CounterMask = 15;
        private readonly MpegTsTrack[] tracks;
        private readonly long[] packets;
        private readonly bool indexedSegment;
        private long earliest = long.MaxValue;
        private long latest = long.MinValue;
        private long videoPackets;
        private bool unknown;

        public MpegTsSizeEstimator(IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator,
            MpegTsWriteOptions? options = null, bool indexedSegment = false, MpegTsSegmentTimeline? precedingTimeline = null)
        {
            ArgumentNullException.ThrowIfNull(streams);
            ArgumentNullException.ThrowIfNull(allocator);
            tracks = MpegTsWriter.CreateTracks(streams, allocator, options ?? new());
            packets = new long[tracks.Length];
            this.indexedSegment = indexedSegment;
            if (precedingTimeline is not null) { Reset(precedingTimeline); }
        }

        /// <summary>Start an independent estimate with the same program, reusing parsed track configuration.</summary>
        public void Reset(MpegTsSegmentTimeline? precedingTimeline = null)
        {
            if (precedingTimeline is not null && !indexedSegment)
            {
                throw new ArgumentException("Only indexed segments can bridge a preceding clock.", nameof(precedingTimeline));
            }
            earliest = precedingTimeline is null ? long.MaxValue : Ticks(precedingTimeline.LastClockDecodeTime);
            latest = long.MinValue;
            videoPackets = 0;
            unknown = false;
            Array.Clear(packets);
        }

        public void AddPacket(int streamIndex, int? payloadBytes, MediaTimestamp? decodeTime)
        {
            long? time = decodeTime is MediaTimestamp dts ? Ticks(dts) : null;
            Accumulate(streamIndex, 1, payloadBytes, time, time);
        }

        /// <summary>Account for a group of access units using an upper bound per unit and
        /// an inclusive interval containing their decode timestamps.</summary>
        public void AddPacketRun(int streamIndex, long packetCount, int? maximumPayloadBytes,
            MediaTimestamp? earliestDecodeTime, MediaTimestamp? latestDecodeTime)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(packetCount);
            if (earliestDecodeTime is MediaTimestamp start && latestDecodeTime is MediaTimestamp end && start.CompareTo(end) > 0)
            {
                throw new ArgumentOutOfRangeException(nameof(latestDecodeTime));
            }
            Accumulate(streamIndex, packetCount, maximumPayloadBytes,
                earliestDecodeTime.HasValue ? Ticks(earliestDecodeTime.Value) : null,
                latestDecodeTime.HasValue ? Ticks(latestDecodeTime.Value) : null);
        }

        /// <summary>Supply an aggregate payload bound and an upper count of access units.
        /// Reserves framing and worst-case packing separately for each unit. A zero payload
        /// charges only framing when another track already covers the interleaved bytes.</summary>
        public void AddPacketTotals(int streamIndex, long packetCount, long totalPayloadBytes,
            MediaTimestamp earliestDecodeTime, MediaTimestamp latestDecodeTime)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(packetCount);
            ArgumentOutOfRangeException.ThrowIfNegative(totalPayloadBytes);
            if (earliestDecodeTime.CompareTo(latestDecodeTime) > 0)
            {
                throw new ArgumentOutOfRangeException(nameof(latestDecodeTime));
            }
            Accumulate(streamIndex, packetCount, totalPayloadBytes, Ticks(earliestDecodeTime), Ticks(latestDecodeTime), aggregate: true);
        }

        private void Accumulate(int streamIndex, long packetCount, long? maximumPayloadBytes, long? first, long? last,
            bool aggregate = false)
        {
            int index = 0;
            while (index < tracks.Length && tracks[index].StreamIndex != streamIndex) { index++; }
            if (index == tracks.Length) { throw new ArgumentOutOfRangeException(nameof(streamIndex)); }
            if (maximumPayloadBytes is null || first is null || last is null)
            {
                unknown = true;
                return;
            }
            if (!aggregate) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPayloadBytes.Value); }
            earliest = Math.Min(earliest, first.Value);
            latest = Math.Max(latest, last.Value);
            MpegTsTrack track = tracks[index];
            if (track.Type == 0x1B) { videoPackets = checked(videoPackets + packetCount); }
            const int maximumAdaptation = 8;
            const int packingAllowance = MpegTsPacket.PayloadSize - 1;
            const int overhead = MpegTsWriter.MaximumPesHeaderBytes + maximumAdaptation + packingAllowance;
            checked
            {
                long units = aggregate ? packetCount : 1;
                long framed = track.MaximumFramedBytes(maximumPayloadBytes.Value, units);
                long bytes = framed + units * overhead;
                // Round the aggregate up as a shared payload may cross a track boundary.
                long count = aggregate ? (bytes + packingAllowance) / MpegTsPacket.PayloadSize
                    : bytes / MpegTsPacket.PayloadSize * packetCount;
                // The shared payload can shift the final continuity counter of this PID.
                if (indexedSegment && maximumPayloadBytes.Value == 0) { count += CounterMask; }
                packets[index] += count;
            }
        }

        public MpegTsSizeEstimate Estimate()
        {
            if (unknown || latest < earliest) { return default; }
            checked
            {
                long span = latest - earliest;
                // One initial PCR may precede the clock track. Further clock-only packets advance by at least one interval.
                long count = 1 + span / MpegTsWriter.PcrInterval;
                long tables = 1 + videoPackets + span / MpegTsWriter.TableInterval;
                count += 2 * Align(tables);
                foreach (long elementary in packets)
                {
                    count += Align(elementary);
                }
                return new(count * MpegTsPacket.Size);
            }
        }

        private long Align(long count) => indexedSegment ? checked(count + CounterMask) & ~(long)CounterMask : count;

        private static long Ticks(MediaTimestamp time) =>
            time.Rescale(MpegTsWriter.Clock, TimestampRounding.NearestEven).Value;
    }
}
