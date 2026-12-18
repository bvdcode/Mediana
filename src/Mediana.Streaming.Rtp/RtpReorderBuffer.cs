// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Holds early datagrams for a caller-selected interval. Ordered packets need no additional copy.</summary>
    public class RtpReorderBuffer : IDisposable
    {
        private readonly Dictionary<ushort, LinkedListNode<RtpBufferedPacket>> queued = [];
        private readonly LinkedList<RtpBufferedPacket> arrivals = [];
        private readonly RtpTrackReceiver receiver;
        private readonly TimeSpan delay;
        private readonly MediaBufferAllocator allocator;
        private readonly TimeProvider clock;
        private ushort furthestQueued;
        private bool draining;
        private bool disposed;

        /// <summary>Borrows the receiver and charges queued payloads to the supplied allocator.</summary>
        public RtpReorderBuffer(RtpTrackReceiver receiver, TimeSpan delay, MediaBufferAllocator allocator)
            : this(receiver, delay, allocator, TimeProvider.System)
        {
        }

        /// <summary>Measures the maximum wait of queued datagrams using the supplied monotonic clock.</summary>
        public RtpReorderBuffer(RtpTrackReceiver receiver, TimeSpan delay, MediaBufferAllocator allocator, TimeProvider clock)
        {
            ArgumentNullException.ThrowIfNull(receiver);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
            this.receiver = receiver;
            this.delay = delay;
            this.allocator = allocator;
            this.clock = clock;
        }

        /// <summary>Identifies the source even while the first packet waits for an earlier sequence.</summary>
        public uint? SynchronizationSource => receiver.SynchronizationSource ?? arrivals.First?.Value.Packet.SynchronizationSource;

        public bool Push(RtpPacket packet)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (draining)
            {
                throw new InvalidOperationException("RTP input is complete.");
            }
            if (!receiver.Accepts(packet) || (queued.Count != 0 &&
                (SynchronizationSource != packet.SynchronizationSource || queued.ContainsKey(packet.Sequence))))
            {
                return false;
            }
            if (receiver.ExpectedSequence is not ushort expected || packet.Sequence == expected || delay == TimeSpan.Zero)
            {
                return receiver.Push(packet);
            }
            if (!receiver.TryAcceptForReordering(packet.Sequence, expected))
            {
                if (!receiver.Push(packet))
                {
                    return false;
                }
                ClearQueue();
                return true;
            }

            long arrival = clock.GetTimestamp();
            int length = checked(packet.Payload.Length + packet.HeaderExtension.Length);
            using WritableMediaBuffer rent = allocator.AllocateForOverwrite(Math.Max(1, length));
            packet.Payload.Span.CopyTo(rent.Span);
            packet.HeaderExtension.Span.CopyTo(rent.Span[packet.Payload.Length..]);
            MediaBuffer saved = rent.Publish(length);
            bool added = false;
            try
            {
                RtpPacket copy = packet with
                {
                    Payload = saved.Memory[..packet.Payload.Length],
                    HeaderExtension = saved.Memory[packet.Payload.Length..]
                };
                LinkedListNode<RtpBufferedPacket> node = new(new(copy, saved, arrival));
                queued.Add(packet.Sequence, node);
                arrivals.AddLast(node);
                if (queued.Count == 1 || unchecked((short)(packet.Sequence - furthestQueued)) > 0)
                {
                    furthestQueued = packet.Sequence;
                }
                added = true;
                return false;
            }
            finally
            {
                if (!added)
                {
                    saved.Dispose();
                }
            }
        }

        /// <summary>Checks whether a sequence can still repair a gap before a buffered datagram.</summary>
        public bool IsMissing(ushort sequence)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return TryGetRepairWindow(out ushort expected, out _) &&
                unchecked((ushort)(sequence - expected)) < unchecked((ushort)(furthestQueued - expected)) &&
                !queued.ContainsKey(sequence);
        }

        private bool TryGetRepairWindow(out ushort expected, out long now)
        {
            expected = default;
            now = default;
            if (draining || arrivals.First is not { } oldest || receiver.ExpectedSequence is not ushort next)
            {
                return false;
            }
            expected = next;
            now = clock.GetTimestamp();
            return clock.GetElapsedTime(oldest.Value.Arrival, now) < delay;
        }

        /// <summary>Fills the destination with the earliest missing sequences before queued packets
        /// that have waited at least minimumAge. A late original or repair removes its sequence from the next snapshot.</summary>
        public int GetPendingNacks(Span<RtcpNack> destination, TimeSpan minimumAge = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfLessThan(minimumAge, TimeSpan.Zero);
            if (destination.IsEmpty || !TryGetRepairWindow(out ushort expected, out long now))
            {
                return 0;
            }
            int furthest = unchecked((ushort)(furthestQueued - expected));
            if (minimumAge > TimeSpan.Zero)
            {
                furthest = 0;
                foreach (RtpBufferedPacket buffered in arrivals)
                {
                    if (clock.GetElapsedTime(buffered.Arrival, now) < minimumAge)
                    {
                        break;
                    }
                    furthest = Math.Max(furthest, unchecked((ushort)(buffered.Packet.Sequence - expected)));
                }
            }
            int count = 0;
            for (int i = 0; i < furthest; i++)
            {
                ushort sequence = unchecked((ushort)(expected + i));
                if (!queued.ContainsKey(sequence) && !RtcpNack.TryAppend(sequence, destination, ref count))
                {
                    break;
                }
            }
            return count;
        }

        public TimeSpan? TimeUntilReady()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (arrivals.First is not { } oldest || receiver.ExpectedSequence is not ushort expected)
            {
                return null;
            }
            if (draining || queued.ContainsKey(expected))
            {
                return TimeSpan.Zero;
            }
            TimeSpan remaining = delay - clock.GetElapsedTime(oldest.Value.Arrival);
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        /// <summary>Ends input and drains buffered datagrams and access units in order without waiting for missing packets.</summary>
        public MediaPacket? ReadRemaining()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            draining = true;
            while (queued.Count != 0)
            {
                if (receiver.Read() is MediaPacket ready)
                {
                    return ready;
                }
                TryRelease();
            }
            receiver.CompleteInput();
            return receiver.Read();
        }

        public bool TryRelease()
        {
            if (TimeUntilReady() != TimeSpan.Zero || receiver.ExpectedSequence is not ushort expected)
            {
                return false;
            }
            if (!queued.Remove(expected, out LinkedListNode<RtpBufferedPacket>? node))
            {
                int minimum = int.MaxValue;
                ushort nearest = expected;
                foreach (ushort candidate in queued.Keys)
                {
                    int distance = unchecked((ushort)(candidate - expected));
                    if (distance < minimum)
                    {
                        minimum = distance;
                        nearest = candidate;
                    }
                }
                node = queued[nearest];
                queued.Remove(nearest);
            }
            arrivals.Remove(node);
            RtpBufferedPacket buffered = node.Value;
            using (buffered.Buffer)
            {
                return receiver.Push(buffered.Packet);
            }
        }

        public void Dispose()
        {
            disposed = true;
            ClearQueue();
            GC.SuppressFinalize(this);
        }

        private void ClearQueue()
        {
            foreach (RtpBufferedPacket buffered in arrivals)
            {
                buffered.Buffer.Dispose();
            }
            queued.Clear();
            arrivals.Clear();
        }
    }
}
