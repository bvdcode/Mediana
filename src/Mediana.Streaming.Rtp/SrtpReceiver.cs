// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Receives SRTP and SRTCP on one SSRC. Use serially with a dedicated inbound key.
    /// A successful call decrypts in place. Replayed and unauthenticated packets leave the window unchanged.</summary>
    public class SrtpReceiver : IDisposable
    {
        private readonly SrtpCipher media;
        private readonly SrtpCipher control;
        private readonly uint source;
        private readonly uint initialRollover;
        private SrtpPacketIndex mediaIndex;
        private long remainingMediaPackets;
        private SrtpPacketIndex controlIndex;

        public SrtpProtectionProfile Profile { get; }

        /// <summary>Number of packets that reached authentication and failed tag verification.</summary>
        public long AuthenticationFailures { get; private set; }

        /// <summary>Use the AES_CM_128_HMAC_SHA1_80 profile.</summary>
        public SrtpReceiver(uint synchronizationSource, ReadOnlySpan<byte> masterKey, ReadOnlySpan<byte> masterSalt,
            uint rolloverCounter = 0)
            : this(SrtpProtectionProfile.Aes128CmSha1Tag80, synchronizationSource, masterKey, masterSalt, rolloverCounter)
        {
        }

        public SrtpReceiver(SrtpProtectionProfile profile, uint synchronizationSource, ReadOnlySpan<byte> masterKey,
            ReadOnlySpan<byte> masterSalt, uint rolloverCounter = 0)
        {
            Profile = profile;
            source = synchronizationSource;
            initialRollover = rolloverCounter;
            (media, control) = SrtpCipher.Create(profile, masterKey, masterSalt, source);
            remainingMediaPackets = profile.RtpKeyLifetime;
        }

        public bool TryUnprotectRtp(Span<byte> datagram, out int length)
        {
            length = 0;
            if (datagram.Length < RtpPacket.FixedHeaderBytes + Profile.RtpOverhead)
            {
                return false;
            }
            Span<byte> packet = datagram[..^Profile.RtpOverhead];
            if (!RtpPacket.TryGetHeader(packet, out int start, out _) ||
                BinaryPrimitives.ReadUInt32BigEndian(packet[8..]) != source)
            {
                return false;
            }
            ushort sequence = BinaryPrimitives.ReadUInt16BigEndian(packet[2..]);
            long index = mediaIndex.Estimate(sequence, initialRollover);
            if (remainingMediaPackets == 0 || !mediaIndex.CanAccept(index))
            {
                return false;
            }
            if (!media.TryUnprotect(datagram, packet.Length, start, index))
            {
                AuthenticationFailures++;
                return false;
            }
            remainingMediaPackets--;
            mediaIndex.Record(index);
            length = packet.Length;
            return true;
        }

        public bool TryUnprotectRtcp(Span<byte> datagram, out int length)
        {
            length = 0;
            if (datagram.Length < 8 + Profile.RtcpOverhead || datagram[0] >> 6 != 2 ||
                BinaryPrimitives.ReadUInt32BigEndian(datagram[4..]) != source)
            {
                return false;
            }
            int size = datagram.Length - Profile.RtcpOverhead;
            uint encoded = BinaryPrimitives.ReadUInt32BigEndian(datagram[(size + Profile.RtcpIndexOffset)..]);
            uint index = encoded & int.MaxValue;
            if (encoded == index || !controlIndex.CanAccept(index))
            {
                return false;
            }
            if (!control.TryUnprotect(datagram, size, 8, index))
            {
                AuthenticationFailures++;
                return false;
            }
            length = size;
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
