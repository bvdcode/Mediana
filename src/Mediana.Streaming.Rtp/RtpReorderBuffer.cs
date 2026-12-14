// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Diagnostics;
using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Holds early datagrams for a caller-selected interval. Ordered packets need no additional copy.</summary>
    public class RtpReorderBuffer : IDisposable
    {
        private readonly Dictionary<ushort, RtpBufferedPacket> queued = [];
        private readonly RtpTrackReceiver receiver;
        private readonly TimeSpan delay;
        private readonly MediaBufferAllocator allocator;
        private long? gapStarted;
        private bool draining;
        private bool disposed;

        /// <summary>Borrows the receiver and charges queued payloads to the supplied allocator.</summary>
        public RtpReorderBuffer(RtpTrackReceiver receiver, TimeSpan delay, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(receiver);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
            this.receiver = receiver;
            this.delay = delay;
            this.allocator = allocator;
        }

        public bool Push(RtpPacket packet)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (draining)
            {
                throw new InvalidOperationException("RTP input is complete.");
            }
            if (!receiver.Accepts(packet))
            {
                return false;
            }
            if (receiver.ExpectedSequence is not ushort expected || packet.Sequence == expected || delay == TimeSpan.Zero)
            {
                bool accepted = receiver.Push(packet);
                if (accepted && queued.Count != 0)
                {
                    gapStarted = Stopwatch.GetTimestamp();
                }
                return accepted;
            }
            if (unchecked((short)(packet.Sequence - expected)) < 0 || queued.ContainsKey(packet.Sequence))
            {
                return false;
            }

            int length = checked(packet.Payload.Length + packet.HeaderExtension.Length);
            using WritableMediaBuffer rent = allocator.Allocate(Math.Max(1, length));
            packet.Payload.Span.CopyTo(rent.Span);
            packet.HeaderExtension.Span.CopyTo(rent.Span[packet.Payload.Length..]);
            using MediaBuffer data = rent.Publish();
            MediaBuffer saved = data.Slice(0, length);
            bool added = false;
            try
            {
                queued.Add(packet.Sequence, new(packet with
                {
                    Payload = saved.Memory[..packet.Payload.Length],
                    HeaderExtension = saved.Memory[packet.Payload.Length..]
                }, saved));
                added = true;
                gapStarted ??= Stopwatch.GetTimestamp();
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

        public TimeSpan? TimeUntilReady()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (queued.Count == 0 || receiver.ExpectedSequence is not ushort expected)
            {
                return null;
            }
            if (draining || queued.ContainsKey(expected))
            {
                return TimeSpan.Zero;
            }
            TimeSpan remaining = delay - Stopwatch.GetElapsedTime(gapStarted!.Value);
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
            if (!queued.Remove(expected, out RtpBufferedPacket? buffered))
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
                buffered = queued[nearest];
                queued.Remove(nearest);
            }
            using (buffered.Buffer)
            {
                gapStarted = queued.Count != 0 ? Stopwatch.GetTimestamp() : null;
                return receiver.Push(buffered.Packet);
            }
        }

        public void Dispose()
        {
            disposed = true;
            foreach (RtpBufferedPacket buffered in queued.Values)
            {
                buffered.Buffer.Dispose();
            }
            queued.Clear();
            gapStarted = null;
            GC.SuppressFinalize(this);
        }
    }
}
