// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>An RTP version 2 packet borrowing its input storage.</summary>
    public readonly record struct RtpPacket(
        byte PayloadType, bool Marker, ushort Sequence, uint Timestamp, uint SynchronizationSource,
        ReadOnlyMemory<byte> Payload)
    {
        internal const int FixedHeaderBytes = 12;

        public ushort? HeaderExtensionProfile { get; init; }
        public ReadOnlyMemory<byte> HeaderExtension { get; init; }

        public static bool TryParse(ReadOnlyMemory<byte> datagram, out RtpPacket packet)
        {
            packet = default;
            ReadOnlySpan<byte> data = datagram.Span;
            if (data.Length < FixedHeaderBytes || (data[0] >> 6) != 2)
            {
                return false;
            }

            int start = FixedHeaderBytes + (data[0] & 15) * sizeof(uint);
            int end = data.Length;
            ushort? extensionProfile = null;
            ReadOnlyMemory<byte> extension = default;
            if (start > end)
            {
                return false;
            }
            if ((data[0] & 0x10) != 0)
            {
                if (end - start < sizeof(uint))
                {
                    return false;
                }
                int extensionLength = sizeof(uint) * (1 + BinaryPrimitives.ReadUInt16BigEndian(data[(start + 2)..]));
                if (extensionLength > end - start)
                {
                    return false;
                }
                extensionProfile = BinaryPrimitives.ReadUInt16BigEndian(data[start..]);
                extension = datagram.Slice(start + sizeof(uint), extensionLength - sizeof(uint));
                start += extensionLength;
            }
            if ((data[0] & 0x20) != 0)
            {
                int padding = data[^1];
                if (padding == 0 || padding > end - start)
                {
                    return false;
                }
                end -= padding;
            }

            packet = new((byte)(data[1] & 127), (data[1] & 128) != 0,
                BinaryPrimitives.ReadUInt16BigEndian(data[2..]), BinaryPrimitives.ReadUInt32BigEndian(data[4..]),
                BinaryPrimitives.ReadUInt32BigEndian(data[8..]), datagram[start..end])
            {
                HeaderExtensionProfile = extensionProfile,
                HeaderExtension = extension
            };
            return true;
        }
    }
}
