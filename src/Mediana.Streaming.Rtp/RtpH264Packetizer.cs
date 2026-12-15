// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>Packetizes a borrowed H.264 access unit in NAL decoding order following RFC 6184.</summary>
    public struct RtpH264Packetizer : IRtpVideoPacketizer
    {
        private RtpNalPacketizer<RtpH264NalSource> packets;

        /// <summary>Use zero for Annex B or the length field width from avcC. The default requires
        /// packetization-mode=1. For absent or zero signaling select SingleNalUnit.
        /// Keep the access unit unchanged until all payloads have been written.</summary>
        public RtpH264Packetizer(ReadOnlyMemory<byte> accessUnit, int lengthSize = 0,
            RtpH264PacketizationMode mode = RtpH264PacketizationMode.NonInterleaved, bool aggregate = true)
        {
            if (accessUnit.IsEmpty)
            {
                throw new ArgumentException("An H.264 access unit cannot be empty.", nameof(accessUnit));
            }
            RtpH264NalSource source = new(accessUnit, lengthSize);
            packets = mode switch
            {
                RtpH264PacketizationMode.SingleNalUnit => new(source, aggregate: false, fragment: false),
                RtpH264PacketizationMode.NonInterleaved => new(source, aggregate, fragment: true),
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };
        }

        /// <summary>Writes a payload without the RTP header. Use one 90 kHz timestamp for the whole access unit.</summary>
        public bool TryWritePayload(scoped Span<byte> destination, out int written, out bool marker) =>
            packets.TryWritePayload(destination, out written, out marker);
    }
}
