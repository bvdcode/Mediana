// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Thread-safe history for a single RTP source. The allocator accounts for both the
    /// packet slots and their metadata. All supplied times use the same monotonic clock.</summary>
    public class RtpRetransmissionBuffer : IDisposable
    {
        private readonly Lock gate = new();
        private readonly RtpHistoryEntry[] entries;
        private readonly WritableMediaBuffer? storage;
        private readonly int reservation;
        private readonly int slotSize;
        private readonly TimeSpan retention;
        private readonly TimeSpan retryInterval;
        private MediaBufferAllocator? budget;
        private int newest = -1;
        private int cursor;
        private int retained;
        private int credit;

        public uint SynchronizationSource { get; }

        public RtpRetransmissionBuffer(uint synchronizationSource, int capacity, int maxPacketBytes, TimeSpan retention,
            TimeSpan retryInterval, MediaBufferAllocator allocator)
            : this(synchronizationSource, capacity, maxPacketBytes, retention, retryInterval, allocator, false)
        {
        }

        /// <summary>Reserves space in the budget for caller-owned immutable datagrams and the index.
        /// Use StoreImmutable for this history. Each datagram must occupy its own exact-length array.</summary>
        public static RtpRetransmissionBuffer ForImmutablePackets(uint synchronizationSource, int capacity,
            int maxPacketBytes, TimeSpan retention, TimeSpan retryInterval, MediaBufferAllocator allocator) =>
            new(synchronizationSource, capacity, maxPacketBytes, retention, retryInterval, allocator, true);

        private RtpRetransmissionBuffer(uint synchronizationSource, int capacity, int maxPacketBytes, TimeSpan retention,
            TimeSpan retryInterval, MediaBufferAllocator allocator, bool immutable)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, ushort.MaxValue + 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(maxPacketBytes, RtpPacket.FixedHeaderBytes);
            ArgumentOutOfRangeException.ThrowIfLessThan(retention, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfLessThan(retryInterval, TimeSpan.Zero);
            SynchronizationSource = synchronizationSource;
            slotSize = maxPacketBytes;
            this.retention = retention;
            this.retryInterval = retryInterval;
            int payloadBytes = checked(capacity * slotSize);
            reservation = checked(capacity * Unsafe.SizeOf<RtpHistoryEntry>() + (immutable ? payloadBytes : 0));
            allocator.Reserve(reservation);
            try
            {
                entries = new RtpHistoryEntry[capacity];
                if (!immutable)
                {
                    storage = allocator.AllocateForOverwrite(payloadBytes);
                }
                budget = allocator;
            }
            finally
            {
                if (budget is null)
                {
                    allocator.Release(reservation);
                }
            }
        }

        /// <summary>Copies a transient datagram before the caller reuses its storage.</summary>
        public bool Store(ReadOnlySpan<byte> datagram, TimeSpan sentAt)
        {
            if (storage is null)
            {
                throw new InvalidOperationException("An immutable history requires StoreImmutable.");
            }
            return StoreCore(datagram, null, sentAt);
        }

        /// <summary>Retains an exact-length array without copying. The caller must never modify or
        /// return the array to a pool. Use Store with a copying history for pooled or reusable input.</summary>
        public bool StoreImmutable(byte[] datagram, TimeSpan sentAt)
        {
            ArgumentNullException.ThrowIfNull(datagram);
            if (storage is not null)
            {
                throw new InvalidOperationException("A copying history requires Store.");
            }
            return StoreCore(datagram, datagram, sentAt);
        }

        private bool StoreCore(ReadOnlySpan<byte> datagram, byte[]? packet, TimeSpan sentAt)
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
                ObjectDisposedException.ThrowIf(budget is null, this);
                int advance = unchecked((short)(sequence - newest));
                if (advance != 1 && newest >= 0)
                {
                    if (advance <= 0)
                    {
                        return false;
                    }
                    Skip(advance - 1);
                }

                newest = sequence;
                int index = cursor + 1;
                if (index == entries.Length)
                {
                    index = 0;
                }
                cursor = index;
                ref RtpHistoryEntry entry = ref entries[index];
                retained += datagram.Length - entry.Length;
                credit = (int)Math.Min(retained, (long)credit + datagram.Length);
                entry.Sent = sentAt.Ticks;
                entry.LastResend = -1;
                entry.Length = datagram.Length;
                if (packet is null)
                {
                    datagram.CopyTo(storage!.Span[(index * slotSize)..]);
                }
                else
                {
                    entry.Packet = packet;
                }
                return true;
            }
        }

        private void Skip(int count)
        {
            if (count >= entries.Length)
            {
                Array.Clear(entries);
                retained = 0;
                cursor = 0;
                return;
            }
            for (int i = 0; i < count; i++)
            {
                if (++cursor == entries.Length)
                {
                    cursor = 0;
                }
                retained -= entries[cursor].Length;
                entries[cursor] = default;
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
                RtpResendResult result = Find(sequence, now, out int index);
                if (result != RtpResendResult.Success)
                {
                    return result;
                }
                ref RtpHistoryEntry entry = ref entries[index];
                ReadOnlySpan<byte> original = entry.Packet is byte[] packet
                    ? packet
                    : storage!.Span.Slice(index * slotSize, entry.Length);
                if (retransmission is null)
                {
                    original.CopyTo(destination);
                    written = original.Length;
                }
                else
                {
                    written = retransmission.WriteRetransmission(original, destination);
                }
                Debit(ref entry, now);
                return RtpResendResult.Success;
            }
        }

        /// <summary>Claims an immutable original for direct sending without copying it to a destination.
        /// The returned memory remains valid after eviction. The same resend policy applies to Write and ClaimImmutable.</summary>
        public RtpResendResult ClaimImmutable(ushort sequence, TimeSpan now, out ReadOnlyMemory<byte> datagram)
        {
            if (storage is not null)
            {
                throw new InvalidOperationException("A copying history requires Write.");
            }
            datagram = default;
            lock (gate)
            {
                RtpResendResult result = Find(sequence, now, out int index);
                if (result == RtpResendResult.Success)
                {
                    ref RtpHistoryEntry entry = ref entries[index];
                    datagram = entry.Packet;
                    Debit(ref entry, now);
                }
                return result;
            }
        }

        private RtpResendResult Find(ushort sequence, TimeSpan now, out int index)
        {
            index = -1;
            ObjectDisposedException.ThrowIf(budget is null, this);
            int distance = unchecked((ushort)(newest - sequence));
            if (newest < 0 || distance >= entries.Length)
            {
                return RtpResendResult.Unavailable;
            }
            index = cursor - distance;
            if (index < 0)
            {
                index += entries.Length;
            }
            ref RtpHistoryEntry entry = ref entries[index];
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

            return RtpResendResult.Success;
        }

        private void Debit(ref RtpHistoryEntry entry, TimeSpan now)
        {
            credit -= entry.Length;
            entry.LastResend = now.Ticks;
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (budget is null)
                {
                    return;
                }
                budget.Release(reservation);
                budget = null;
                if (storage is null)
                {
                    Array.Clear(entries);
                }
                storage?.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}
