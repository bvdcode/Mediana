// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Streaming.Rtp
{
    /// <summary>RFC 3550 reception statistics for one established source. Process calls sequentially.</summary>
    public class RtcpReceptionStatistics(uint synchronizationSource, TimeProvider? clock = null)
    {
        // RFC 3550 Appendix A.1, after source validation.
        private const int MaxDropout = 3000;
        private const int MaxMisorder = 100;
        private readonly TimeProvider time = clock ?? TimeProvider.System;
        private long highest = -1;
        private int restartSequence = -1;
        private long lost;
        private long previousHighest = -1;
        private long previousLost;
        private uint transit;
        private long jitter;
        private long reportArrival;

        public uint SynchronizationSource { get; } = synchronizationSource;
        public RtcpSenderReport? LastSenderReport { get; private set; }

        /// <summary>Processes an arrival before deduplication or reordering. Both times use the RTP clock rate.
        /// A large sequence jump is ignored until a consecutive packet confirms a source restart.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void RecordPacket(ushort sequence, uint timestamp, uint arrivalTimestamp)
        {
            uint currentTransit = unchecked(arrivalTimestamp - timestamp);
            if (sequence == unchecked((ushort)(highest + 1)) && highest >= 0)
            {
                highest++;
            }
            else if (!RecordDiscontinuity(sequence, currentTransit))
            {
                return;
            }

            restartSequence = -1;
            long variation = unchecked((int)(currentTransit - transit));
            transit = currentTransit;
            // Branchless absolute value including a modular delta of int.MinValue.
            long sign = variation >> 63;
            jitter += ((variation ^ sign) - sign) - ((jitter + 8) >> 4);
        }

        private bool RecordDiscontinuity(ushort sequence, uint currentTransit)
        {
            if (highest < 0)
            {
                Start(sequence, currentTransit);
                return false;
            }
            int step = unchecked((ushort)(sequence - highest));
            if (step < MaxDropout)
            {
                highest += step;
                lost += step - 1;
                return true;
            }
            if (step > 65536 - MaxMisorder)
            {
                lost--;
                return true;
            }
            if (sequence == restartSequence)
            {
                LastSenderReport = null;
                Start(sequence, currentTransit);
            }
            else
            {
                restartSequence = unchecked((ushort)(sequence + 1));
            }
            return false;
        }

        private void Start(ushort sequence, uint currentTransit)
        {
            highest = sequence;
            previousHighest = sequence - 1;
            restartSequence = -1;
            lost = 0;
            previousLost = 0;
            transit = currentTransit;
            jitter = 0;
        }

        /// <summary>Records the sender clock and local receipt time. Ignores reports about other sources.</summary>
        public void RecordSenderReport(RtcpSenderReport report)
        {
            if (report.SynchronizationSource == SynchronizationSource)
            {
                LastSenderReport = report;
                reportArrival = time.GetTimestamp();
            }
        }

        /// <summary>Returns the current counters without ending the reporting interval.</summary>
        public RtcpReceptionReport? CurrentReport => highest < 0 ? null : CreateReport();

        /// <summary>Closes a reporting interval. A source with no new arrivals is omitted from the report.</summary>
        public bool TryTakeReport(out RtcpReceptionReport report)
        {
            if (highest == previousHighest && lost == previousLost)
            {
                report = default;
                return false;
            }
            report = CreateReport();
            previousHighest = highest;
            previousLost = lost;
            return true;
        }

        private RtcpReceptionReport CreateReport()
        {
            long interval = highest - previousHighest;
            long missing = lost - previousLost;
            byte fraction = missing > 0 ? (byte)(missing * 256 / interval) : (byte)0;
            int cumulative = (int)Math.Clamp(lost, RtcpReceptionReport.MinLost, RtcpReceptionReport.MaxLost);
            uint last = 0;
            uint delay = 0;
            if (LastSenderReport is RtcpSenderReport sender)
            {
                last = unchecked((uint)(sender.NtpTimestamp >> 16));
                long ticks = time.GetElapsedTime(reportArrival).Ticks;
                delay = ticks >= 65536L * TimeSpan.TicksPerSecond
                    ? uint.MaxValue : (uint)(ticks * 65536 / TimeSpan.TicksPerSecond);
            }
            return new(SynchronizationSource, fraction, cumulative, unchecked((uint)highest), (uint)(jitter >> 4), last, delay);
        }
    }
}
