// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Share a sequence space across all RTP and RTX writers on the same transport.</summary>
    public class RtpTransportSequenceWriter
    {
        private int previous;
        private readonly bool twoByteHeader;
        public byte ExtensionId { get; }

        public RtpTransportSequenceWriter(byte extensionId, ushort initialSequence, bool twoByteHeader = false)
        {
            ArgumentOutOfRangeException.ThrowIfZero(extensionId);
            ExtensionId = extensionId;
            previous = initialSequence - 1;
            this.twoByteHeader = twoByteHeader || extensionId > 14;
        }

        internal static int BlockBytes(RtpTransportFeedbackRequest? request) => request.HasValue ? 12 : 8;

        internal ushort WriteBlock(Span<byte> destination, RtpTransportFeedbackRequest? request)
        {
            int size = BlockBytes(request);
            Span<byte> block = destination[..size];
            ushort profile = twoByteHeader ? RtpHeaderExtensions.TwoBytes : RtpHeaderExtensions.OneByte;
            BinaryPrimitives.WriteUInt16BigEndian(block, profile);
            BinaryPrimitives.WriteUInt16BigEndian(block[2..], (ushort)(size / 4 - 1));
            ushort next = Next();
            int bytes = new RtpTransportSequence(next, request).WriteElement(ExtensionId, block[4..], twoByteHeader);
            block[(4 + bytes)..].Clear();
            return next;
        }

        internal ushort Restamp(Span<byte> data)
        {
            ushort next = Next();
            BinaryPrimitives.WriteUInt16BigEndian(data, next);
            data[2..].Clear();
            return next;
        }

        private ushort Next() => unchecked((ushort)Interlocked.Increment(ref previous));
    }
}
