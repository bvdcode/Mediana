// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Globalization;

namespace Mediana.Streaming.Rtp
{
    /// <summary>RFC 4588 mapping between a retransmission payload type and its original media payload type.</summary>
    public readonly record struct RtpRetransmissionFormat
    {
        public byte PayloadType { get; }
        public byte AssociatedPayloadType { get; }

        public RtpRetransmissionFormat(byte payloadType, byte associatedPayloadType)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(payloadType, (byte)127);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(associatedPayloadType, (byte)127);
            ArgumentOutOfRangeException.ThrowIfEqual(payloadType, associatedPayloadType);
            PayloadType = payloadType;
            AssociatedPayloadType = associatedPayloadType;
        }

        public static bool TryMatch(RtpPayloadDescription media, RtpPayloadDescription candidate,
            out RtpRetransmissionFormat format)
        {
            ArgumentNullException.ThrowIfNull(media);
            ArgumentNullException.ThrowIfNull(candidate);
            format = default;
            if (!candidate.Encoding.Equals("rtx", StringComparison.OrdinalIgnoreCase) ||
                candidate.Kind != media.Kind || candidate.ClockRate != media.ClockRate ||
                candidate.PayloadType == media.PayloadType || candidate.ClockRate <= 0 ||
                candidate.PayloadType > 127 || media.PayloadType > 127)
            {
                return false;
            }
            RtpFormatParameters parameters = new(candidate.FormatParameters);
            if (!byte.TryParse(parameters.Get("apt"), NumberStyles.None, CultureInfo.InvariantCulture, out byte associated) ||
                associated != media.PayloadType)
            {
                return false;
            }
            format = new(candidate.PayloadType, associated);
            return true;
        }

        /// <summary>Restores the original packet as a borrowed view. The caller associates the RTX source
        /// with the original SSRC through signaling or an outstanding request.</summary>
        public bool TryRestore(RtpPacket retransmission, uint mediaSource, out RtpPacket original)
        {
            if (PayloadType == AssociatedPayloadType || retransmission.PayloadType != PayloadType ||
                retransmission.Payload.Length < sizeof(ushort))
            {
                original = default;
                return false;
            }
            original = retransmission with
            {
                PayloadType = AssociatedPayloadType,
                SynchronizationSource = mediaSource,
                Sequence = BinaryPrimitives.ReadUInt16BigEndian(retransmission.Payload.Span),
                Payload = retransmission.Payload[sizeof(ushort)..]
            };
            return true;
        }
    }
}
