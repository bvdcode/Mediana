// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Protects SRTP and SRTCP in place on one SSRC. Use serially with a unique outbound
    /// master key and salt. Retain protected datagrams for retransmission instead of encrypting them again.</summary>
    public class SrtpSender : IDisposable
    {
        /// <summary>RTP overhead for the default profile only. For a negotiated profile use Profile.RtpOverhead.</summary>
        public const int RtpOverhead = SrtpProtectionProfile.DefaultTagLength;
        /// <summary>RTCP overhead for the default profile only. For a negotiated profile use Profile.RtcpOverhead.</summary>
        public const int RtcpOverhead = sizeof(uint) + SrtpProtectionProfile.DefaultTagLength;
        private readonly SrtpCipher media;
        private readonly SrtpCipher control;
        private readonly uint source;
        private readonly uint initialRollover;
        private SrtpPacketIndex mediaIndex;
        private long remainingMediaPackets;
        private long previous = -1;
        private uint controlIndex;

        public SrtpProtectionProfile Profile { get; }

        /// <summary>Use the AES_CM_128_HMAC_SHA1_80 profile.</summary>
        public SrtpSender(uint synchronizationSource, ReadOnlySpan<byte> masterKey, ReadOnlySpan<byte> masterSalt,
            uint rolloverCounter = 0)
            : this(SrtpProtectionProfile.Aes128CmSha1Tag80, synchronizationSource, masterKey, masterSalt, rolloverCounter)
        {
        }

        public SrtpSender(SrtpProtectionProfile profile, uint synchronizationSource, ReadOnlySpan<byte> masterKey,
            ReadOnlySpan<byte> masterSalt, uint rolloverCounter = 0)
        {
            Profile = profile;
            source = synchronizationSource;
            initialRollover = rolloverCounter;
            (media, control) = SrtpCipher.Create(profile, masterKey, masterSalt, source);
            remainingMediaPackets = profile.RtpKeyLifetime;
        }

        /// <summary>Protect an RTP packet in increasing sequence order. Return the new datagram length.</summary>
        public int ProtectRtp(Span<byte> datagram, int length)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(length, datagram.Length - Profile.RtpOverhead);
            Span<byte> packet = datagram[..length];
            if (!RtpPacket.TryGetLayout(packet, out int start, out _, out _) ||
                BinaryPrimitives.ReadUInt32BigEndian(packet[8..]) != source)
            {
                throw new ArgumentException("Expected an RTP packet for the configured source.", nameof(datagram));
            }
            ushort sequence = BinaryPrimitives.ReadUInt16BigEndian(packet[2..]);
            long index = mediaIndex.Estimate(sequence, initialRollover);
            if (index <= previous || index >= 1L << 48 || remainingMediaPackets == 0)
            {
                throw new InvalidOperationException("The SRTP packet index must increase without exhausting the key.");
            }
            previous = index;
            mediaIndex.Record(index);
            remainingMediaPackets--;
            int size = length + Profile.RtpOverhead;
            media.Protect(datagram[..size], length, start, index);
            return size;
        }

        /// <summary>Protect an RTCP packet or compound report. Return the new datagram length.</summary>
        public int ProtectRtcp(Span<byte> datagram, int length)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(length, datagram.Length - Profile.RtcpOverhead);
            if (length < 8 || datagram[0] >> 6 != 2 || BinaryPrimitives.ReadUInt32BigEndian(datagram[4..]) != source)
            {
                throw new ArgumentException("Expected an RTCP report for the configured source.", nameof(datagram));
            }
            if (controlIndex > int.MaxValue)
            {
                throw new InvalidOperationException("The SRTCP index is exhausted. A new key is required.");
            }
            uint index = controlIndex++;
            int size = length + Profile.RtcpOverhead;
            BinaryPrimitives.WriteUInt32BigEndian(datagram[(length + Profile.RtcpIndexOffset)..], index | 0x80000000u);
            control.Protect(datagram[..size], length, 8, index);
            return size;
        }

        public void Dispose()
        {
            media.Dispose();
            control.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
