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
        public const int FixedHeaderBytes = 12;

        public ushort? HeaderExtensionProfile { get; init; }
        public ReadOnlyMemory<byte> HeaderExtension { get; init; }

        /// <summary>Locates a negotiated RFC 8285 element. The value borrows the datagram.</summary>
        public bool TryGetHeaderExtension(byte id, out ReadOnlyMemory<byte> value)
        {
            if (HeaderExtensionProfile is ushort profile &&
                RtpHeaderExtensions.TryLocate(profile, HeaderExtension.Span, id, out int offset, out int length))
            {
                value = HeaderExtension.Slice(offset, length);
                return true;
            }
            value = default;
            return false;
        }

        public static bool TryParse(ReadOnlyMemory<byte> datagram, out RtpPacket packet)
        {
            packet = default;
            ReadOnlySpan<byte> data = datagram.Span;
            if (!TryGetLayout(data, out int start, out int end, out int extensionStart))
            {
                return false;
            }
            ushort? extensionProfile = null;
            ReadOnlyMemory<byte> extension = default;
            if (extensionStart != 0)
            {
                extensionProfile = BinaryPrimitives.ReadUInt16BigEndian(data[extensionStart..]);
                extension = datagram[(extensionStart + sizeof(uint))..start];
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

        internal static bool TryGetLayout(ReadOnlySpan<byte> data, out int start, out int end, out int extensionStart)
        {
            end = data.Length;
            if (!TryGetHeader(data, out start, out extensionStart))
            {
                return false;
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
            return true;
        }

        internal static bool TryGetHeader(ReadOnlySpan<byte> data, out int start, out int extensionStart)
        {
            start = 0;
            int end = data.Length;
            extensionStart = 0;
            if (data.Length < FixedHeaderBytes || (data[0] >> 6) != 2)
            {
                return false;
            }

            start = FixedHeaderBytes + (data[0] & 15) * sizeof(uint);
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
                extensionStart = start;
                start += extensionLength;
            }
            return true;
        }
    }
}
