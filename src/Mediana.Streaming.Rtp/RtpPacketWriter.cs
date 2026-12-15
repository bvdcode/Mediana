// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Writes RTP v2 datagrams for one synchronization source. Calls must be sequential.
    /// The destination includes the fixed RTP header and excludes UDP, IP and transport protection.</summary>
    public class RtpPacketWriter
    {
        private uint packetCount;
        private uint octetCount;

        public byte PayloadType { get; }
        public uint SynchronizationSource { get; }
        public ushort NextSequence { get; private set; }

        public RtpPacketWriter(byte payloadType, uint synchronizationSource, ushort initialSequence)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(payloadType, (byte)127);
            PayloadType = payloadType;
            SynchronizationSource = synchronizationSource;
            NextSequence = initialSequence;
        }

        /// <summary>Provides counters for emitted packets. Both clock readings must represent the same instant.</summary>
        public RtcpSenderReport CreateSenderReport(ulong ntpTimestamp, uint rtpTimestamp) =>
            new(SynchronizationSource, ntpTimestamp, rtpTimestamp, packetCount, octetCount);

        /// <summary>Write successive packets with the same timestamp until false is returned.
        /// The sequence advances only for emitted datagrams.</summary>
        public bool TryWriteVideo<TPacketizer>(ref TPacketizer packetizer, uint timestamp, scoped Span<byte> destination,
            out int written) where TPacketizer : struct, IRtpVideoPacketizer, allows ref struct
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, RtpPacket.FixedHeaderBytes, nameof(destination));
            Span<byte> payload = destination[RtpPacket.FixedHeaderBytes..];
            if (!packetizer.TryWritePayload(payload, out int length, out bool marker))
            {
                written = 0;
                return false;
            }
            if ((uint)length > (uint)payload.Length)
            {
                throw new InvalidOperationException("The packetizer reported a payload length outside its destination.");
            }
            WriteHeader(destination, timestamp, marker, length);
            written = RtpPacket.FixedHeaderBytes + length;
            return true;
        }

        /// <summary>Writes an already packetized payload with the supplied RTP clock and marker.</summary>
        public int WritePacket(ReadOnlySpan<byte> payload, uint timestamp, bool marker, Span<byte> destination)
        {
            if (payload.Length > destination.Length - RtpPacket.FixedHeaderBytes)
            {
                throw new ArgumentException("The destination cannot hold the RTP header and payload.", nameof(destination));
            }
            payload.CopyTo(destination[RtpPacket.FixedHeaderBytes..]);
            WriteHeader(destination, timestamp, marker, payload.Length);
            return RtpPacket.FixedHeaderBytes + payload.Length;
        }

        /// <summary>Wraps a plaintext RTP datagram in RFC 4588 RTX. Use a separate writer for the
        /// retransmission stream. The original and destination may start at the same address.</summary>
        public int WriteRetransmission(ReadOnlySpan<byte> original, Span<byte> destination)
        {
            if (!RtpPacket.TryGetLayout(original, out int header, out int end, out _) ||
                (original[1] & 127) == PayloadType)
            {
                throw new ArgumentException("RTX requires a valid RTP packet with a distinct payload type.", nameof(original));
            }
            int length = checked(end + sizeof(ushort));
            ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, length, nameof(destination));
            if (original.Overlaps(destination, out int offset) && offset != 0)
            {
                throw new ArgumentException("Overlapping RTP buffers must share a start address.", nameof(destination));
            }

            ushort sequence = BinaryPrimitives.ReadUInt16BigEndian(original[2..]);
            original[header..end].CopyTo(destination[(header + sizeof(ushort))..]);
            original[..header].CopyTo(destination);
            destination[0] &= 0xdf;
            destination[1] = (byte)(PayloadType | (original[1] & 128));
            BinaryPrimitives.WriteUInt16BigEndian(destination[header..], sequence);
            StampPacket(destination, length - header);
            return length;
        }

        private void WriteHeader(Span<byte> destination, uint timestamp, bool marker, int payloadBytes)
        {
            destination[0] = 0x80;
            destination[1] = (byte)(PayloadType | (marker ? 128 : 0));
            BinaryPrimitives.WriteUInt32BigEndian(destination[4..], timestamp);
            StampPacket(destination, payloadBytes);
        }

        private void StampPacket(Span<byte> destination, int payloadBytes)
        {
            BinaryPrimitives.WriteUInt16BigEndian(destination[2..], NextSequence);
            BinaryPrimitives.WriteUInt32BigEndian(destination[8..], SynchronizationSource);
            packetCount = unchecked(packetCount + 1);
            octetCount = unchecked(octetCount + (uint)payloadBytes);
            NextSequence = unchecked((ushort)(NextSequence + 1));
        }
    }
}
