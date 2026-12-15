// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Thread-safe history for a single RTP source. The allocator accounts for both the
    /// packet slots and their metadata. All supplied times use the same monotonic clock.</summary>
    public class RtpRetransmissionBuffer : IDisposable
    {
        private readonly Lock gate = new();
        private readonly WritableMediaBuffer storage;
        private readonly int metadataBytes;
        private readonly int capacity;
        private readonly int slotSize;
        private readonly TimeSpan retention;
        private readonly TimeSpan retryInterval;
        private int newest = -1;
        private int cursor;
        private int retained;
        private int credit;

        public uint SynchronizationSource { get; }

        public RtpRetransmissionBuffer(uint synchronizationSource, int capacity, int maxPacketBytes, TimeSpan retention,
            TimeSpan retryInterval, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, ushort.MaxValue + 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(maxPacketBytes, RtpPacket.FixedHeaderBytes);
            ArgumentOutOfRangeException.ThrowIfLessThan(retention, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfLessThan(retryInterval, TimeSpan.Zero);
            SynchronizationSource = synchronizationSource;
            this.capacity = capacity;
            slotSize = maxPacketBytes;
            this.retention = retention;
            this.retryInterval = retryInterval;
            metadataBytes = capacity * Unsafe.SizeOf<RtpHistoryEntry>();
            storage = allocator.AllocateForOverwrite(checked(metadataBytes + capacity * slotSize));
            storage.Span[..metadataBytes].Clear();
        }

        /// <summary>Copies one outgoing datagram in transmission order. Gaps advance the history.
        /// Duplicate, late or unrelated datagrams are ignored.</summary>
        public bool Store(ReadOnlySpan<byte> datagram, TimeSpan sentAt)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(sentAt, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(datagram.Length, slotSize, nameof(datagram));
            if (datagram.Length < RtpPacket.FixedHeaderBytes || (datagram[0] >> 6) != 2 ||
                BinaryPrimitives.ReadUInt32BigEndian(datagram[8..]) != SynchronizationSource)
            {
                return false;
            }

            int sequence = BinaryPrimitives.ReadUInt16BigEndian(datagram[2..]);
            lock (gate)
            {
                Span<byte> buffer = storage.Span;
                Span<RtpHistoryEntry> entries = MemoryMarshal.Cast<byte, RtpHistoryEntry>(buffer[..metadataBytes]);
                int advance = newest < 0 ? 1 : unchecked((short)(sequence - newest));
                if (advance < 1)
                {
                    return false;
                }
                if (advance >= capacity)
                {
                    entries.Clear();
                    retained = 0;
                    cursor = 0;
                }
                else
                {
                    for (int i = 0; i < advance; i++)
                    {
                        if (++cursor == capacity)
                        {
                            cursor = 0;
                        }
                        retained -= entries[cursor].Length;
                        entries[cursor].Length = 0;
                    }
                }
                newest = sequence;
                entries[cursor] = new() { Sent = sentAt.Ticks, LastResend = -1, Length = datagram.Length };
                datagram.CopyTo(buffer[(metadataBytes + cursor * slotSize)..]);
                retained += datagram.Length;
                credit = (int)Math.Min(retained, (long)credit + datagram.Length);
                return true;
            }
        }

        /// <summary>Writes the original datagram, or wraps plaintext in RTX if an exclusive RTX writer is supplied.
        /// Each successful resend consumes the original packet's byte count from the history's resend budget.</summary>
        public RtpResendResult Write(ushort sequence, TimeSpan now, Span<byte> destination, out int written,
            RtpPacketWriter? retransmission = null)
        {
            written = 0;
            lock (gate)
            {
                Span<byte> buffer = storage.Span;
                int distance = unchecked((ushort)(newest - sequence));
                if (newest < 0 || distance >= capacity)
                {
                    return RtpResendResult.Unavailable;
                }
                int index = cursor - distance;
                if (index < 0)
                {
                    index += capacity;
                }
                ref RtpHistoryEntry entry = ref MemoryMarshal.Cast<byte, RtpHistoryEntry>(buffer[..metadataBytes])[index];
                if (entry.Length == 0 || now.Ticks < entry.Sent || now.Ticks - entry.Sent > retention.Ticks)
                {
                    return RtpResendResult.Unavailable;
                }
                if (entry.LastResend >= 0 && now.Ticks - entry.LastResend < retryInterval.Ticks)
                {
                    return RtpResendResult.RecentlySent;
                }
                if (credit < entry.Length)
                {
                    return RtpResendResult.BudgetExhausted;
                }

                ReadOnlySpan<byte> original = buffer.Slice(metadataBytes + index * slotSize, entry.Length);
                if (retransmission is null)
                {
                    original.CopyTo(destination);
                    written = original.Length;
                }
                else
                {
                    written = retransmission.WriteRetransmission(original, destination);
                }
                credit -= entry.Length;
                entry.LastResend = now.Ticks;
                return RtpResendResult.Written;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                storage.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}
