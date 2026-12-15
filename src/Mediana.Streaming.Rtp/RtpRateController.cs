// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Sender-side control of one RTP transport for one receiver. Record successful sends
    /// from all media and repair sources. Supply verified reports in arrival order with the same
    /// monotonic local clock. Calls may originate on different threads.</summary>
    public class RtpRateController : IDisposable
    {
        private const double LossHold = 0.02;
        private const double LossDecrease = 0.10;
        private const double BackoffFactor = 0.85;
        private const double DeliveryMargin = 0.95;
        private const double MaximumGrowth = 1.08;
        private const long RecoveryIntervalTicks = TimeSpan.TicksPerMillisecond * 200;
        private const double DeliveryHeadroom = 1.5;
        private readonly RtpHistoryGate? gate;
        private readonly WritableMediaBuffer history;
        private readonly int minimum;
        private readonly int maximum;
        private readonly TimeSpan interval;
        private RtpDeliveryWindow window;
        private long highest = -1;
        private int nextSlot;
        private long started = -1;
        private long lastFeedback;
        private long lastReduction;
        private uint generation = 1;
        private int target;
        private int congestionRate;
        private bool recovering;
        private bool previousDeficit;

        public int TargetBitRate => Volatile.Read(ref target);

        /// <summary>Rates in bits per second. History covers transport numbers including gaps.
        /// The default update interval is half a second. A rapid drop or confirmed recovery
        /// of delivery capacity can trigger earlier estimates.
        /// Set singleThreaded only when all calls including disposal are serialized by the caller.</summary>
        public RtpRateController(int minimumBitRate, int initialBitRate, int maximumBitRate,
            int historyPackets, MediaBufferAllocator allocator, TimeSpan? updateInterval = null, bool singleThreaded = false)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minimumBitRate);
            ArgumentOutOfRangeException.ThrowIfLessThan(initialBitRate, minimumBitRate);
            ArgumentOutOfRangeException.ThrowIfLessThan(maximumBitRate, initialBitRate);
            ArgumentOutOfRangeException.ThrowIfLessThan(historyPackets, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(historyPackets, RtpTransportRecorder.MaxHistoryPackets);
            interval = updateInterval ?? TimeSpan.FromMilliseconds(500);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero, nameof(updateInterval));
            gate = singleThreaded ? null : new RtpHistoryGate();
            minimum = minimumBitRate;
            target = initialBitRate;
            maximum = maximumBitRate;
            history = allocator.Allocate(historyPackets * Unsafe.SizeOf<RtpSentPacket>());
            // A custom memory manager may run application code on span access.
            if (gate is not null && MemoryMarshal.TryGetMemoryManager<byte, MemoryManager<byte>>(history.Memory, out _))
            {
                gate.Promote();
            }
        }

        private RtpHistoryScope Enter() => gate is null ? default : gate.Enter();

        private Span<RtpSentPacket> Packets => MemoryMarshal.Cast<byte, RtpSentPacket>(history.Span);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private long Extend(ushort sequence) => highest < 0 ? (1L << 16) + sequence :
            highest + unchecked((short)(sequence - highest));

        /// <summary>Records the transport sequence, not the per-source RTP sequence. Returns false
        /// for duplicate sends and numbers outside the history. RTX needs its own transport number.</summary>
        public bool RecordSent(ushort sequence, int bytes, TimeSpan sentAt)
        {
            RtpTransmission packet = new(sequence, bytes, sentAt);
            packet.Validate();
            if (gate is not null && !gate.TryEnterExclusive())
            {
                return StoreShared(gate, packet);
            }
            try
            {
                return Store(Packets, packet);
            }
            finally
            {
                gate?.ReleaseExclusive();
            }
        }

        private bool StoreShared(RtpHistoryGate shared, RtpTransmission packet)
        {
            using Lock.Scope scope = shared.EnterShared();
            return Store(Packets, packet);
        }

        /// <summary>Records a burst of completed sends in one operation. Returns the number of
        /// new entries. Submit the entire burst before processing its feedback.</summary>
        public int RecordSent(ReadOnlySpan<RtpTransmission> transmissions)
        {
            foreach (RtpTransmission transmission in transmissions)
            {
                transmission.Validate();
            }
            using (Enter())
            {
                Span<RtpSentPacket> packets = Packets;
                int stored = 0;
                foreach (RtpTransmission transmission in transmissions)
                {
                    if (Store(packets, transmission))
                    {
                        stored++;
                    }
                }
                return stored;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Store(Span<RtpSentPacket> packets, RtpTransmission packet)
        {
            long number = Extend(packet.Sequence);
            int index = nextSlot;
            if (number != highest + 1)
            {
                if (number <= highest - packets.Length)
                {
                    return false;
                }
                index = (int)(number % packets.Length);
                if (packets[index].Number == number)
                {
                    return false;
                }
            }
            if (number > highest)
            {
                highest = number;
                nextSlot = index + 1 == packets.Length ? 0 : index + 1;
            }
            if (started < 0)
            {
                started = packet.SentAt.Ticks;
            }
            packets[index] = new() { Number = number, SentTicks = packet.SentAt.Ticks, Bytes = packet.Bytes };
            return true;
        }

        /// <summary>Each packet contributes at most once. A late acknowledgement can correct
        /// a missing status until its interval closes. Returns true only for a new estimate.</summary>
        public bool TryUpdate(RtcpTransportFeedback report, TimeSpan receivedAt, out RtpRateEstimate estimate)
        {
            estimate = default;
            using (Enter())
            {
                Span<RtpSentPacket> packets = Packets;
                ArgumentOutOfRangeException.ThrowIfLessThan(receivedAt.Ticks, lastFeedback, nameof(receivedAt));
                bool newTime = receivedAt.Ticks > lastFeedback;
                lastFeedback = receivedAt.Ticks;
                if (highest < 0 || report.StatusCount == 0)
                {
                    return false;
                }
                RecordFeedback(report, packets);
                long elapsed = receivedAt.Ticks - started;
                if (window.Received == 0 && window.Lost == 0)
                {
                    return false;
                }
                bool early = elapsed < interval.Ticks && (!recovering || elapsed < RecoveryIntervalTicks);
                if (!early)
                {
                    estimate = new(target, window.DeliveryBitRate, window.Finish(), window.Received, window.Lost);
                }
                else if (newTime && window.TryMeasureCongestion(target, out int delivery, out TimeSpan growth))
                {
                    estimate = new(target, delivery, growth, window.Received, window.Lost);
                }
                else
                {
                    return false;
                }
                int next = SelectRate(estimate, elapsed, early);
                if (next < target)
                {
                    lastReduction = receivedAt.Ticks;
                }
                Volatile.Write(ref target, next);
                estimate = estimate with { TargetBitRate = next };
                window = default;
                started = receivedAt.Ticks;
                if (++generation == 0)
                {
                    generation = 1;
                }
                return true;
            }
        }

        private void RecordFeedback(RtcpTransportFeedback report, Span<RtpSentPacket> packets)
        {
            int offset = report.StatusCount - 1;
            long number = Extend(unchecked((ushort)(report.BaseSequence + offset))) - offset;
            long oldest = Math.Max(0, highest - packets.Length + 1);
            int index = (int)(Math.Max(oldest, number) % packets.Length);
            uint arrival = report.ReferenceTime << 8;
            foreach (RtcpTransportStatus status in report)
            {
                arrival = unchecked(arrival + (uint)status.DeltaTicks.GetValueOrDefault());
                long current = number++;
                if (current < oldest || current > highest)
                {
                    continue;
                }
                ref RtpSentPacket item = ref packets[index];
                if (++index == packets.Length)
                {
                    index = 0;
                }
                if (item.Number != current || item.Bytes == 0 || item.SentTicks < lastReduction || item.SentTicks > lastFeedback)
                {
                    continue;
                }
                if (status.Received)
                {
                    if (item.LossWindow == 0 || item.LossWindow == generation)
                    {
                        window.Receive(item.SentTicks, item.Bytes, arrival, report.IncludesTimestamps, item.LossWindow != 0);
                    }
                    item.Bytes = 0;
                }
                else if (item.LossWindow == 0)
                {
                    item.LossWindow = generation;
                    window.ReportLoss();
                }
            }
        }

        private int SelectRate(RtpRateEstimate estimate, long elapsed, bool early)
        {
            double loss = estimate.LossFraction;
            double next = target;
            recovering = false;
            if (loss > LossDecrease)
            {
                next *= 1 - 0.5 * loss;
            }
            bool deficit = loss >= LossHold && estimate.DeliveryBitRate < target * DeliveryMargin;
            bool persistentDeficit = previousDeficit && deficit;
            previousDeficit = deficit;
            if ((early || estimate.QueueGrowth > TimeSpan.Zero || persistentDeficit) && estimate.DeliveryBitRate is int delivered)
            {
                congestionRate = Math.Min(target, delivered);
                next = Math.Min(next, congestionRate * BackoffFactor);
            }
            else if (loss < LossHold && !(estimate.QueueGrowth < TimeSpan.Zero))
            {
                recovering = IsRecoveryConfirmed(estimate);
                long growthPeriod = recovering ? RecoveryIntervalTicks : TimeSpan.TicksPerSecond;
                next *= Math.Pow(MaximumGrowth, Math.Min(1, (double)elapsed / growthPeriod));
                if (estimate.DeliveryBitRate is int measured)
                {
                    next = Math.Min(next, Math.Max(target, measured * DeliveryHeadroom));
                }
            }
            return (int)Math.Clamp(Math.Round(next), minimum, maximum);
        }

        private bool IsRecoveryConfirmed(RtpRateEstimate estimate) =>
            congestionRate > 0 && estimate.QueueGrowth == TimeSpan.Zero &&
            estimate.DeliveryBitRate is int delivered && delivered >= target * BackoffFactor &&
            Math.Min(target, delivered) * DeliveryMargin > congestionRate;

        public void Dispose()
        {
            using (gate is null ? default : gate.EnterShared())
            {
                history.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}
