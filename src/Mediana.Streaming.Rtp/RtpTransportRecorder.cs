// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Collects arrivals across the RTP sources of one transport. Use a common monotonic
    /// clock and sequential calls. Drain requested reports before recording more packets.</summary>
    public class RtpTransportRecorder : IDisposable
    {
        private const int HalfSequenceSpace = 1 << 15;
        private const long DeltaTicks = TimeSpan.TicksPerMicrosecond * 250;
        private const int DeltasPerReference = 256;
        private const long Missing = -1;
        private readonly WritableMediaBuffer storage;
        private readonly int capacity;
        private readonly bool onRequest;
        private long highest = Missing;
        private long begin;
        private long end;
        private bool timed = true;

        public uint SenderSource { get; }
        public byte NextFeedbackCount { get; private set; }
        public int PendingCount => (int)(end - begin);
        /// <summary>Statuses outside the retained window before they could be reported.</summary>
        public long UnavailableCount { get; private set; }

        /// <summary>Capacity counts sequence positions, including gaps. Up to half a sequence space
        /// can be ordered unambiguously. On-request mode uses the count and timing flag from transport-wide-cc-02.</summary>
        public RtpTransportRecorder(uint senderSource, int capacity, MediaBufferAllocator allocator,
            bool onRequest = false, byte initialFeedbackCount = 0)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, HalfSequenceSpace);
            SenderSource = senderSource;
            NextFeedbackCount = initialFeedbackCount;
            this.capacity = capacity;
            this.onRequest = onRequest;
            storage = allocator.AllocateForOverwrite(capacity * (sizeof(long) + Unsafe.SizeOf<RtcpTransportStatus>()));
            Arrivals.Fill(Missing);
        }

        private Span<long> Arrivals => MemoryMarshal.Cast<byte, long>(storage.Span[..(capacity * sizeof(long))]);
        private Span<RtcpTransportStatus> Statuses =>
            MemoryMarshal.Cast<byte, RtcpTransportStatus>(storage.Span[(capacity * sizeof(long))..]);

        public bool Record(RtpPacket packet, byte extensionId, TimeSpan arrival) =>
            RtpTransportSequence.TryRead(packet, extensionId, out RtpTransportSequence sequence) && Record(sequence, arrival);

        /// <summary>Returns false for a duplicate or a packet older than the history window.</summary>
        public bool Record(RtpTransportSequence sequence, TimeSpan arrival)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(arrival, TimeSpan.Zero);
            if (onRequest && begin != end)
            {
                throw new InvalidOperationException("Drain the requested transport feedback before recording another packet.");
            }
            Span<long> arrivals = Arrivals;
            long previous = highest;
            long number = previous == Missing ? (1L << 16) + sequence.Sequence :
                previous + unchecked((short)(sequence.Sequence - previous));
            if (number <= previous - capacity)
            {
                return false;
            }
            int index = (int)(number % capacity);
            if (number > previous)
            {
                if (previous != Missing)
                {
                    ClearGap(arrivals, index, (int)(number - previous));
                }
                highest = number;
            }
            else if (arrivals[index] != Missing)
            {
                return false;
            }
            arrivals[index] = arrival.Ticks;
            if (onRequest)
            {
                if (sequence.Request is not { SequenceCount: > 0 } request)
                {
                    return true;
                }
                timed = request.IncludeTimestamps;
                end = number + 1;
                begin = end - request.SequenceCount;
            }
            else
            {
                long first = previous == Missing ? number : Math.Min(number, previous + 1);
                if (begin == end)
                {
                    begin = first;
                    end = number + 1;
                }
                else
                {
                    begin = Math.Min(first, begin);
                    end = Math.Max(end, number + 1);
                }
            }
            long oldest = highest - capacity + 1;
            if (begin < oldest)
            {
                UnavailableCount += oldest - begin;
                begin = oldest;
            }
            return true;
        }

        private static void ClearGap(Span<long> arrivals, int index, int advance)
        {
            if (advance == 1)
            {
                return;
            }
            int skipped = Math.Min(advance - 1, arrivals.Length - 1);
            int before = Math.Min(skipped, index);
            arrivals.Slice(index - before, before).Fill(Missing);
            int wrapped = skipped - before;
            if (wrapped != 0)
            {
                arrivals[^wrapped..].Fill(Missing);
            }
        }

        /// <summary>Writes one report to a buffer of at least 24 bytes. Repeat until false.
        /// Reports split at the destination size or when a timestamp difference exceeds the signed delta field.</summary>
        public bool TryWriteFeedback(uint mediaSource, Span<byte> destination, out int written)
        {
            written = 0;
            Span<long> arrivals = Arrivals;
            if (begin == end)
            {
                return false;
            }

            Span<RtcpTransportStatus> statuses = Statuses;
            int count = Collect(arrivals, statuses, destination.Length, out uint reference);
            written = RtcpTransportFeedback.WritePrefix(SenderSource, mediaSource, reference, NextFeedbackCount,
                statuses[..count], destination, timed, out int consumed);
            begin += consumed;
            NextFeedbackCount = unchecked((byte)(NextFeedbackCount + 1));
            return true;
        }

        private int Collect(ReadOnlySpan<long> arrivals, Span<RtcpTransportStatus> statuses, int bytes, out uint reference)
        {
            long previous = Missing;
            int index = (int)(begin % capacity);
            int count = 0;
            int deltaBytes = 0;
            reference = 0;
            for (long number = begin; number < end; number++)
            {
                ushort sequence = unchecked((ushort)number);
                long ticks = arrivals[index];
                if (ticks == Missing)
                {
                    statuses[count] = RtcpTransportStatus.Missing(sequence);
                }
                else if (!timed)
                {
                    statuses[count] = RtcpTransportStatus.WithoutTime(sequence);
                }
                else
                {
                    if (previous == Missing)
                    {
                        long units = ticks / (DeltaTicks * DeltasPerReference);
                        reference = (uint)(units & 0xffffff);
                        previous = units * DeltasPerReference;
                    }
                    // Round relative to the last *encoded* arrival so rounding error cannot accumulate.
                    long delta = Math.DivRem(ticks, DeltaTicks, out long fraction) - previous;
                    if (fraction > DeltaTicks / 2 || (fraction == DeltaTicks / 2 && delta >= 0))
                    {
                        delta++;
                    }
                    if (delta is < short.MinValue or > short.MaxValue)
                    {
                        break;
                    }
                    previous += delta;
                    statuses[count] = RtcpTransportStatus.WithDelta(sequence, (short)delta);
                    deltaBytes += statuses[count].Symbol;
                }
                count++;
                if (deltaBytes >= bytes)
                {
                    break;
                }
                if (++index == capacity)
                {
                    index = 0;
                }
            }
            return count;
        }

        public void Dispose()
        {
            storage.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
