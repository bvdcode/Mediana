// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    public static class RtcpPackets
    {
        /// <summary>Finds a BYE for the specified RTP source in an RTCP datagram.</summary>
        public static bool ContainsGoodbye(ReadOnlySpan<byte> data, uint source)
        {
            while (RtcpPacket.TryRead(data, out RtcpPacket packet))
            {
                if (packet.ContainsGoodbye(source))
                {
                    return true;
                }
                data = data[packet.Length..];
            }
            return false;
        }

        /// <summary>Writes a compound SR and SDES packet. The canonical name is UTF-8 encoded.</summary>
        public static int WriteSenderReport(RtcpSenderReport sender, ReadOnlySpan<RtcpReceptionReport> reports,
            ReadOnlySpan<byte> canonicalName, Span<byte> destination)
        {
            int length = WriteCompound(RtcpPacket.Sender, sender.SynchronizationSource, 28, reports, canonicalName, destination);
            BinaryPrimitives.WriteUInt64BigEndian(destination[8..], sender.NtpTimestamp);
            BinaryPrimitives.WriteUInt32BigEndian(destination[16..], sender.RtpTimestamp);
            BinaryPrimitives.WriteUInt32BigEndian(destination[20..], sender.PacketCount);
            BinaryPrimitives.WriteUInt32BigEndian(destination[24..], sender.OctetCount);
            return length;
        }

        /// <summary>Writes a compound RR and SDES packet. The canonical name is UTF-8 encoded.</summary>
        public static int WriteReceiverReport(uint receiver, ReadOnlySpan<RtcpReceptionReport> reports,
            ReadOnlySpan<byte> canonicalName, Span<byte> destination) =>
            WriteCompound(RtcpPacket.Receiver, receiver, 8, reports, canonicalName, destination);

        private static int WriteCompound(byte type, uint source, int headerBytes, ReadOnlySpan<RtcpReceptionReport> reports,
            ReadOnlySpan<byte> name, Span<byte> destination)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(reports.Length, 31, nameof(reports));
            if (name.Length is 0 or > byte.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(name));
            }
            int reportBytes = headerBytes + reports.Length * RtcpReceptionReport.Bytes;
            int descriptionBytes = (11 + name.Length + 3) & ~3;
            int total = reportBytes + descriptionBytes;
            ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, total, nameof(destination));

            Span<byte> description = destination.Slice(reportBytes, descriptionBytes);
            name.CopyTo(description[10..]);
            description[(10 + name.Length)..].Clear();
            WriteHeader(description, RtcpPacket.Description, 1, source);
            description[8] = 1;
            description[9] = (byte)name.Length;
            WriteHeader(destination[..reportBytes], type, reports.Length, source);
            foreach (RtcpReceptionReport report in reports)
            {
                report.Write(destination[headerBytes..]);
                headerBytes += RtcpReceptionReport.Bytes;
            }
            return total;
        }

        internal static void WriteHeader(Span<byte> data, byte type, int count, uint source)
        {
            data[0] = (byte)(0x80 | count);
            data[1] = type;
            BinaryPrimitives.WriteUInt16BigEndian(data[2..], (ushort)(data.Length / 4 - 1));
            BinaryPrimitives.WriteUInt32BigEndian(data[4..], source);
        }
    }
}
