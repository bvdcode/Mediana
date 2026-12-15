// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>One borrowed RTCP packet from a possibly compound datagram.</summary>
    public readonly ref struct RtcpPacket
    {
        internal const byte Sender = 200;
        internal const byte Receiver = 201;
        internal const byte Description = 202;
        private const byte Goodbye = 203;
        private readonly ReadOnlySpan<byte> data;

        private RtcpPacket(ReadOnlySpan<byte> data, int length)
        {
            this.data = data;
            Length = length;
        }

        /// <summary>Bytes to advance to the next packet, including padding.</summary>
        public int Length { get; }
        public byte PacketType => data[1];
        private int Count => data[0] & 31;
        public int ReportCount => PacketType is Sender or Receiver ? Count : 0;
        public uint? Reporter => PacketType is Sender or Receiver ? BinaryPrimitives.ReadUInt32BigEndian(data[4..]) : null;

        public static bool TryRead(ReadOnlySpan<byte> datagram, out RtcpPacket packet)
        {
            packet = default;
            if (datagram.Length < 4 || (datagram[0] >> 6) != 2)
            {
                return false;
            }
            int length = (BinaryPrimitives.ReadUInt16BigEndian(datagram[2..]) + 1) * 4;
            if (length > datagram.Length)
            {
                return false;
            }
            int bytes = length;
            if ((datagram[0] & 32) != 0)
            {
                int padding = datagram[^1];
                bool transportFeedback = datagram[1] == RtcpFeedback.Transport && (datagram[0] & 31) == RtcpTransportFeedback.Format;
                if (length != datagram.Length || padding == 0 || (!transportFeedback && (padding & 3) != 0))
                {
                    return false;
                }
                bytes -= padding;
            }
            int count = datagram[0] & 31;
            int minimum = datagram[1] switch
            {
                Sender => 28 + count * RtcpReceptionReport.Bytes,
                Receiver => 8 + count * RtcpReceptionReport.Bytes,
                Description => 4 + count * 8,
                Goodbye => 4 + count * 4,
                RtcpFeedback.Transport or RtcpFeedback.Payload => 12,
                _ => 4
            };
            if (bytes < minimum)
            {
                return false;
            }
            packet = new(datagram[..bytes], length);
            return true;
        }

        public bool TryGetFeedback(out RtcpFeedback feedback) => RtcpFeedback.TryRead(data, out feedback);

        /// <summary>Set includeTimestamps to false only when the sender requested an untimed transport report.</summary>
        public bool TryGetTransportFeedback(out RtcpTransportFeedback feedback, bool includeTimestamps = true) =>
            RtcpTransportFeedback.TryRead(data, includeTimestamps, out feedback);

        public bool TryGetSenderReport(out RtcpSenderReport report)
        {
            if (PacketType != Sender)
            {
                report = default;
                return false;
            }
            report = new(BinaryPrimitives.ReadUInt32BigEndian(data[4..]), BinaryPrimitives.ReadUInt64BigEndian(data[8..]),
                BinaryPrimitives.ReadUInt32BigEndian(data[16..]), BinaryPrimitives.ReadUInt32BigEndian(data[20..]),
                BinaryPrimitives.ReadUInt32BigEndian(data[24..]));
            return true;
        }

        public RtcpReceptionReport GetReport(int index)
        {
            if ((uint)index >= (uint)ReportCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            int start = PacketType == Sender ? 28 : 8;
            return RtcpReceptionReport.Read(data[(start + index * RtcpReceptionReport.Bytes)..]);
        }

        public bool ContainsGoodbye(uint source)
        {
            if (PacketType == Goodbye)
            {
                for (int i = 0; i < Count; i++)
                {
                    if (BinaryPrimitives.ReadUInt32BigEndian(data[(4 + i * 4)..]) == source)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Looks up the UTF-8 CNAME item for one SSRC in an SDES packet.</summary>
        public bool TryGetCanonicalName(uint source, out ReadOnlySpan<byte> name)
        {
            name = default;
            if (PacketType != Description)
            {
                return false;
            }
            int offset = 4;
            for (int i = 0; i < Count && offset <= data.Length - 4; i++)
            {
                bool match = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]) == source;
                offset += 4;
                ReadOnlySpan<byte> candidate = default;
                while (offset < data.Length && data[offset] != 0)
                {
                    byte item = data[offset++];
                    if (offset == data.Length)
                    {
                        return false;
                    }
                    int size = data[offset++];
                    if (size > data.Length - offset)
                    {
                        return false;
                    }
                    if (item == 1 && match)
                    {
                        candidate = data.Slice(offset, size);
                    }
                    offset += size;
                }
                if (offset == data.Length)
                {
                    return false;
                }
                if (!candidate.IsEmpty)
                {
                    name = candidate;
                    return true;
                }
                offset = (offset + 4) & ~3;
            }
            return false;
        }
    }
}
