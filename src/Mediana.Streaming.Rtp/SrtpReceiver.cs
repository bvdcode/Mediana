// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Receives AES_CM_128_HMAC_SHA1_80 on one SSRC. Use serially with a dedicated inbound key.
    /// A successful call decrypts in place. Replayed and unauthenticated packets leave the window unchanged.</summary>
    public class SrtpReceiver : IDisposable
    {
        private readonly SrtpCipher media;
        private readonly SrtpCipher control;
        private readonly uint source;
        private readonly uint initialRollover;
        private SrtpPacketIndex mediaIndex;
        private SrtpPacketIndex controlIndex;

        public SrtpReceiver(uint synchronizationSource, ReadOnlySpan<byte> masterKey, ReadOnlySpan<byte> masterSalt,
            uint rolloverCounter = 0)
        {
            source = synchronizationSource;
            initialRollover = rolloverCounter;
            (media, control) = SrtpCipher.Create(masterKey, masterSalt);
        }

        public bool TryUnprotectRtp(Span<byte> datagram, out int length)
        {
            length = 0;
            if (datagram.Length < RtpPacket.FixedHeaderBytes + SrtpCipher.TagLength)
            {
                return false;
            }
            Span<byte> packet = datagram[..^SrtpCipher.TagLength];
            if (!RtpPacket.TryGetHeader(packet, out int start, out _) ||
                BinaryPrimitives.ReadUInt32BigEndian(packet[8..]) != source)
            {
                return false;
            }
            ushort sequence = BinaryPrimitives.ReadUInt16BigEndian(packet[2..]);
            long index = mediaIndex.Estimate(sequence, initialRollover);
            if (!mediaIndex.CanAccept(index) || !media.Verify(datagram, (uint)(index >> 16)))
            {
                return false;
            }
            media.Transform(packet[start..], source, index);
            mediaIndex.Record(index);
            length = packet.Length;
            return true;
        }

        public bool TryUnprotectRtcp(Span<byte> datagram, out int length)
        {
            length = 0;
            if (datagram.Length < 8 + SrtpSender.RtcpOverhead || datagram[0] >> 6 != 2 ||
                BinaryPrimitives.ReadUInt32BigEndian(datagram[4..]) != source)
            {
                return false;
            }
            uint encoded = BinaryPrimitives.ReadUInt32BigEndian(datagram[^SrtpSender.RtcpOverhead..]);
            uint index = encoded & int.MaxValue;
            if (encoded == index || !controlIndex.CanAccept(index) || !control.Verify(datagram, null))
            {
                return false;
            }
            length = datagram.Length - SrtpSender.RtcpOverhead;
            control.Transform(datagram[8..length], source, index);
            controlIndex.Record(index);
            return true;
        }

        public void Dispose()
        {
            media.Dispose();
            control.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
