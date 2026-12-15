// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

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
        public RtpTransportSequenceWriter? Transport { get; init; }
        public ushort? LastTransportSequence { get; private set; }
        /// <summary>Optional request consumed by the next successfully emitted original media packet.</summary>
        public RtpTransportFeedbackRequest? NextFeedbackRequest { get; set; }

        public int HeaderBytes
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Transport is null ? RtpPacket.FixedHeaderBytes :
                RtpPacket.FixedHeaderBytes + RtpTransportSequenceWriter.BlockBytes(NextFeedbackRequest);
        }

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
            int header = GetMediaHeaderBytes();
            ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, header, nameof(destination));
            Span<byte> payload = destination[header..];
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
            written = header + length;
            return true;
        }

        /// <summary>Writes an already packetized payload with the supplied RTP clock and marker.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int WritePacket(ReadOnlySpan<byte> payload, uint timestamp, bool marker, Span<byte> destination)
        {
            int header = GetMediaHeaderBytes();
            if (payload.Length > destination.Length - header)
            {
                throw new ArgumentException("The destination cannot hold the RTP header and payload.", nameof(destination));
            }
            payload.CopyTo(destination[header..]);
            WriteHeader(destination, timestamp, marker, payload.Length);
            return header + payload.Length;
        }

        /// <summary>Wraps a plaintext RTP datagram in RFC 4588 RTX. Use a separate writer for the
        /// retransmission stream. The original and destination may start at the same address.</summary>
        public int WriteRetransmission(ReadOnlySpan<byte> original, Span<byte> destination)
        {
            if (!RtpPacket.TryGetLayout(original, out int header, out int end, out int extension) ||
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

            int position = 0;
            int bytes = 0;
            if (Transport is not null)
            {
                if (extension == 0 || !RtpHeaderExtensions.TryLocate(
                    BinaryPrimitives.ReadUInt16BigEndian(original[extension..]), original[(extension + 4)..header],
                    Transport.ExtensionId, out position, out bytes) || bytes is not (2 or 4))
                {
                    throw new ArgumentException("RTX requires the negotiated transport sequence on the original.", nameof(original));
                }
                position += extension + 4;
            }
            ushort sequence = BinaryPrimitives.ReadUInt16BigEndian(original[2..]);
            original[header..end].CopyTo(destination[(header + sizeof(ushort))..]);
            original[..header].CopyTo(destination);
            destination[0] &= 0xdf;
            destination[1] = (byte)(PayloadType | (original[1] & 128));
            BinaryPrimitives.WriteUInt16BigEndian(destination[header..], sequence);
            if (Transport is not null)
            {
                LastTransportSequence = Transport.Restamp(destination.Slice(position, bytes));
            }
            StampPacket(destination, length - header);
            return length;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int GetMediaHeaderBytes()
        {
            if (NextFeedbackRequest.HasValue && Transport is null)
            {
                throw new InvalidOperationException("Transport feedback requires a transport sequence writer.");
            }
            return HeaderBytes;
        }

        private void WriteHeader(Span<byte> destination, uint timestamp, bool marker, int payloadBytes)
        {
            destination[0] = 0x80;
            destination[1] = (byte)(PayloadType | (marker ? 128 : 0));
            BinaryPrimitives.WriteUInt32BigEndian(destination[4..], timestamp);
            if (Transport is not null)
            {
                WriteTransportExtension(destination, Transport);
            }
            StampPacket(destination, payloadBytes);
        }

        private void WriteTransportExtension(Span<byte> destination, RtpTransportSequenceWriter transport)
        {
            destination[0] |= 0x10;
            LastTransportSequence = transport.WriteBlock(destination[RtpPacket.FixedHeaderBytes..], NextFeedbackRequest);
            NextFeedbackRequest = null;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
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
