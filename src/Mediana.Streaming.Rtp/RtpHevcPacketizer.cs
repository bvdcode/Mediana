// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>Packetizes one borrowed HEVC access unit for RFC 7798 single-stream transmission in decoding order.</summary>
    public struct RtpHevcPacketizer : IRtpVideoPacketizer
    {
        private RtpNalPacketizer<RtpHevcNalSource> packets;

        /// <summary>Use zero for Annex B or the NAL length field width from the HEVC configuration record.
        /// The input must remain unchanged until the last payload has been written.</summary>
        public RtpHevcPacketizer(ReadOnlyMemory<byte> accessUnit, int lengthSize = 0, bool aggregate = true)
        {
            if (lengthSize is not (0 or 1 or 2 or 4))
            {
                throw new ArgumentOutOfRangeException(nameof(lengthSize));
            }
            if (accessUnit.IsEmpty)
            {
                throw new ArgumentException("An HEVC access unit cannot be empty.", nameof(accessUnit));
            }
            packets = new(new(accessUnit, lengthSize), aggregate, fragment: true);
        }

        /// <summary>Writes one payload excluding the RTP header. Keep the same 90 kHz timestamp until marker is true.</summary>
        public bool TryWritePayload(scoped Span<byte> destination, out int written, out bool marker) =>
            packets.TryWritePayload(destination, out written, out marker);
    }
}
