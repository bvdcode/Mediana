// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Receives an ordered RTP track with sequence validation and an extended media clock.</summary>
    public class RtpTrackReceiver : IDisposable
    {
        private readonly IRtpDepacketizer depacketizer;
        private readonly byte payloadType;
        private uint? sender;
        private uint? lastTimestamp;
        private ushort? lastSequence;
        private long position;
        private long origin = -1;
        private bool completed;
        private bool disposed;

        public RtpTrackReceiver(byte payloadType, IRtpDepacketizer depacketizer)
        {
            ArgumentNullException.ThrowIfNull(depacketizer);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(payloadType, (byte)127);
            this.payloadType = payloadType;
            this.depacketizer = depacketizer;
        }

        public EncodedStreamInfo Stream => depacketizer.Stream;
        public uint? SynchronizationSource => sender;
        public ushort? ExpectedSequence => lastSequence is ushort last ? unchecked((ushort)(last + 1)) : null;

        /// <summary>RTP clock value corresponding to media time zero, once signalled or received.</summary>
        public uint? TimestampOrigin
        {
            get
            {
                long value = Volatile.Read(ref origin);
                return value < 0 ? null : (uint)value;
            }
        }

        public bool Accepts(RtpPacket packet) => packet.PayloadType == payloadType &&
            (sender is not uint source || source == packet.SynchronizationSource);

        /// <summary>Sets the initial clock and first sequence announced by the transport before any packet arrives.</summary>
        public void SetOrigin(uint timestamp, ushort? sequence = null) => SetOriginCore(timestamp, sequence);

        /// <summary>Sets the first expected sequence independently of the clock origin.</summary>
        public void SetInitialSequence(ushort sequence) => SetOriginCore(null, sequence);

        private void SetOriginCore(uint? timestamp, ushort? sequence)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (sender is not null || completed)
            {
                throw new InvalidOperationException("RTP media has already started.");
            }
            if (timestamp is uint ticks)
            {
                lastTimestamp = ticks;
                Volatile.Write(ref origin, ticks);
            }
            if (sequence is ushort firstSequence)
            {
                lastSequence = unchecked((ushort)(firstSequence - 1));
            }
        }

        /// <summary>Ignores duplicates, late packets and packets from another payload type or synchronization source.</summary>
        public bool Push(RtpPacket packet)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed)
            {
                throw new InvalidOperationException("RTP input is complete.");
            }
            if (!Accepts(packet))
            {
                return false;
            }
            int steps = lastSequence is ushort previous ? unchecked((short)(packet.Sequence - previous)) : 1;
            if (steps <= 0)
            {
                return false;
            }
            long next = lastTimestamp is uint last ? checked(position + unchecked((int)(packet.Timestamp - last))) : 0;
            depacketizer.Push(packet, new MediaTimestamp(next, Stream.TimeBase), steps - 1);
            if (lastTimestamp is null)
            {
                Volatile.Write(ref origin, packet.Timestamp);
            }
            sender = packet.SynchronizationSource;
            position = next;
            lastSequence = packet.Sequence;
            lastTimestamp = packet.Timestamp;
            return true;
        }

        public MediaPacket? Read()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return depacketizer.Read();
        }

        /// <summary>Ends the track. Read until null to drain any complete reordered access units.</summary>
        public void CompleteInput()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!completed)
            {
                depacketizer.CompleteInput();
                completed = true;
            }
        }

        public void Dispose()
        {
            if (!disposed)
            {
                disposed = true;
                depacketizer.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}
