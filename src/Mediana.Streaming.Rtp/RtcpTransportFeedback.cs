// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Borrowed transport-wide congestion control feedback (RTPFB, FMT 15).</summary>
    public readonly ref struct RtcpTransportFeedback
    {
        internal const int Format = 15;
        private const int HeaderBytes = 20;
        private const uint MaxReferenceTime = 0xffffff;
        private readonly ReadOnlySpan<byte> chunks;
        private readonly ReadOnlySpan<byte> deltas;

        public uint SenderSource { get; }
        public uint MediaSource { get; }
        public ushort BaseSequence { get; }
        public ushort StatusCount { get; }
        /// <summary>Low 24 bits of the receiver's clock in 64 millisecond units.</summary>
        public uint ReferenceTime { get; }
        public byte FeedbackCount { get; }
        public bool IncludesTimestamps { get; }

        private RtcpTransportFeedback(ReadOnlySpan<byte> data, int deltaOffset, int deltaBytes, bool includeTimestamps)
        {
            SenderSource = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
            MediaSource = BinaryPrimitives.ReadUInt32BigEndian(data[8..]);
            BaseSequence = BinaryPrimitives.ReadUInt16BigEndian(data[12..]);
            StatusCount = BinaryPrimitives.ReadUInt16BigEndian(data[14..]);
            ReferenceTime = BinaryPrimitives.ReadUInt32BigEndian(data[16..]) >> 8;
            FeedbackCount = data[19];
            IncludesTimestamps = includeTimestamps;
            chunks = data[HeaderBytes..deltaOffset];
            deltas = data.Slice(deltaOffset, deltaBytes);
        }

        public RtcpTransportStatuses GetEnumerator() => new(chunks, deltas, BaseSequence, StatusCount);

        internal static bool TryRead(ReadOnlySpan<byte> data, bool includeTimestamps, out RtcpTransportFeedback feedback)
        {
            feedback = default;
            if (data.Length < HeaderBytes || data[1] != RtcpFeedback.Transport || (data[0] & 31) != Format)
            {
                return false;
            }
            int remaining = BinaryPrimitives.ReadUInt16BigEndian(data[14..]);
            if (remaining == 0)
            {
                return false;
            }
            int offset = HeaderBytes;
            int deltaBytes = 0;
            while (remaining > 0)
            {
                if (!BinaryPrimitives.TryReadUInt16BigEndian(data[offset..], out ushort chunk) ||
                    !RtcpTransportChunk.TryMeasure(chunk, remaining, out int count, out int bytes))
                {
                    return false;
                }
                remaining -= count;
                offset += sizeof(ushort);
                deltaBytes += bytes;
            }

            if (!includeTimestamps)
            {
                deltaBytes = 0;
            }
            int end = offset + deltaBytes;
            if (end > data.Length || (end != data.Length &&
                ((data[0] & 32) != 0 || data.Length - end > 3 || data[end..].ContainsAnyExcept((byte)0))))
            {
                return false;
            }
            feedback = new(data, offset, deltaBytes, includeTimestamps);
            return true;
        }

        /// <summary>Writes consecutive statuses. A padded message must be last in a compound packet.
        /// Request untimed feedback explicitly when using transport-wide-cc-02 without timestamps.</summary>
        public static int Write(uint sender, uint media, uint referenceTime, byte feedbackCount,
            ReadOnlySpan<RtcpTransportStatus> statuses, Span<byte> destination, bool includeTimestamps = true)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(referenceTime, MaxReferenceTime);
            ArgumentOutOfRangeException.ThrowIfLessThan(statuses.Length, 1, nameof(statuses));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(statuses.Length, ushort.MaxValue, nameof(statuses));
            for (int i = 0; i < statuses.Length; i++)
            {
                RtcpTransportStatus status = statuses[i];
                if (status.Sequence != unchecked((ushort)(statuses[0].Sequence + i)) ||
                    (status.Received && status.DeltaTicks.HasValue != includeTimestamps))
                {
                    throw new ArgumentException("Transport feedback requires consecutive sequences and one timing mode.", nameof(statuses));
                }
            }
            int length = WritePrefix(sender, media, referenceTime, feedbackCount, statuses, destination,
                includeTimestamps, out int consumed);
            ArgumentOutOfRangeException.ThrowIfLessThan(consumed, statuses.Length, nameof(destination));
            return length;
        }

        internal static int WritePrefix(uint sender, uint media, uint referenceTime, byte feedbackCount,
            ReadOnlySpan<RtcpTransportStatus> statuses, Span<byte> destination, bool includeTimestamps, out int consumed)
        {
            int capacity = destination.Length & ~3;
            ArgumentOutOfRangeException.ThrowIfLessThan(capacity, HeaderBytes + 4, nameof(destination));
            int offset = HeaderBytes;
            int deltaBytes = 0;
            consumed = 0;
            while (consumed < statuses.Length)
            {
                int available = capacity - offset - sizeof(ushort) - deltaBytes;
                if (available < 0)
                {
                    break;
                }
                ReadOnlySpan<RtcpTransportStatus> rest = statuses[consumed..];
                ushort chunk = RtcpTransportChunk.Encode(rest, out int count);
                if (includeTimestamps)
                {
                    RtcpTransportChunk.TryMeasure(chunk, count, out _, out int size);
                    if (size > available)
                    {
                        size = 0;
                        int fits = 0;
                        while (fits < count && size + rest[fits].Symbol <= available)
                        {
                            size += rest[fits++].Symbol;
                        }
                        if (fits == 0)
                        {
                            break;
                        }
                        chunk = RtcpTransportChunk.Encode(rest[..fits], out count);
                    }
                    deltaBytes += size;
                }
                BinaryPrimitives.WriteUInt16BigEndian(destination[offset..], chunk);
                offset += sizeof(ushort);
                consumed += count;
            }
            statuses = statuses[..consumed];
            int end = offset + deltaBytes;
            int length = (end + 3) & ~3;
            RtcpPackets.WriteHeader(destination[..length], RtcpFeedback.Transport, Format, sender);
            BinaryPrimitives.WriteUInt32BigEndian(destination[8..], media);
            BinaryPrimitives.WriteUInt16BigEndian(destination[12..], statuses[0].Sequence);
            BinaryPrimitives.WriteUInt16BigEndian(destination[14..], (ushort)statuses.Length);
            BinaryPrimitives.WriteUInt32BigEndian(destination[16..], (referenceTime << 8) | feedbackCount);
            if (includeTimestamps)
            {
                foreach (RtcpTransportStatus status in statuses)
                {
                    if (status.DeltaTicks is not short delta)
                    {
                        continue;
                    }
                    if (unchecked((ushort)delta) <= byte.MaxValue)
                    {
                        destination[offset++] = (byte)delta;
                    }
                    else
                    {
                        BinaryPrimitives.WriteInt16BigEndian(destination[offset..], delta);
                        offset += sizeof(short);
                    }
                }
            }
            if (length != end)
            {
                destination[0] |= 32;
                destination[end..length].Clear();
                destination[length - 1] = (byte)(length - end);
            }
            return length;
        }
    }
}
