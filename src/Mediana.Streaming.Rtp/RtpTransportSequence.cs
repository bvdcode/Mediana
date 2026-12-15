// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Transport-wide sequence number independent of the sequence space of each media source.</summary>
    public readonly record struct RtpTransportSequence(ushort Sequence, RtpTransportFeedbackRequest? Request = null)
    {
        public const string ExtensionUri = "http://www.ietf.org/id/draft-holmer-rmcat-transport-wide-cc-extensions-01";
        public const string RequestExtensionUri = "http://www.webrtc.org/experiments/rtp-hdrext/transport-wide-cc-02";

        public static bool TryRead(RtpPacket packet, byte extensionId, out RtpTransportSequence value)
        {
            value = default;
            return packet.TryGetHeaderExtension(extensionId, out ReadOnlyMemory<byte> data) && TryRead(data.Span, out value);
        }

        public static bool TryRead(ReadOnlySpan<byte> data, out RtpTransportSequence value)
        {
            if (data.Length is not (2 or 4))
            {
                value = default;
                return false;
            }
            RtpTransportFeedbackRequest? request = data.Length == 4
                ? new RtpTransportFeedbackRequest(BinaryPrimitives.ReadUInt16BigEndian(data[2..]))
                : null;
            value = new(BinaryPrimitives.ReadUInt16BigEndian(data), request);
            return true;
        }

        /// <summary>Writes one RFC 8285 element without the extension block header or alignment padding.</summary>
        public int WriteElement(byte extensionId, Span<byte> destination, bool twoByteHeader = false)
        {
            ArgumentOutOfRangeException.ThrowIfZero(extensionId);
            int length = Request.HasValue ? 4 : 2;
            int offset = twoByteHeader || extensionId > 14 ? 2 : 1;
            ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, length + offset, nameof(destination));
            if (offset == 1)
            {
                destination[0] = (byte)((extensionId << 4) | (length - 1));
            }
            else
            {
                destination[0] = extensionId;
                destination[1] = (byte)length;
            }
            BinaryPrimitives.WriteUInt16BigEndian(destination[offset..], Sequence);
            if (Request is RtpTransportFeedbackRequest request)
            {
                BinaryPrimitives.WriteUInt16BigEndian(destination[(offset + 2)..], request.Value);
            }
            return length + offset;
        }
    }
}
