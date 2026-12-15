// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Protects AES_CM_128_HMAC_SHA1_80 in place on one SSRC. Use serially with a unique outbound
    /// master key and salt. Retain protected datagrams for retransmission instead of encrypting them again.</summary>
    public class SrtpSender : IDisposable
    {
        public const int RtpOverhead = SrtpCipher.TagLength;
        public const int RtcpOverhead = sizeof(uint) + SrtpCipher.TagLength;
        private readonly SrtpCipher media;
        private readonly SrtpCipher control;
        private readonly uint source;
        private readonly uint initialRollover;
        private SrtpPacketIndex mediaIndex;
        private long previous = -1;
        private uint controlIndex;

        public SrtpSender(uint synchronizationSource, ReadOnlySpan<byte> masterKey, ReadOnlySpan<byte> masterSalt,
            uint rolloverCounter = 0)
        {
            source = synchronizationSource;
            initialRollover = rolloverCounter;
            (media, control) = SrtpCipher.Create(masterKey, masterSalt);
        }

        /// <summary>Protect an RTP packet in increasing sequence order. Return the new datagram length.</summary>
        public int ProtectRtp(Span<byte> datagram, int length)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(length, datagram.Length - RtpOverhead);
            Span<byte> packet = datagram[..length];
            if (!RtpPacket.TryGetLayout(packet, out int start, out _, out _) ||
                BinaryPrimitives.ReadUInt32BigEndian(packet[8..]) != source)
            {
                throw new ArgumentException("Expected an RTP packet for the configured source.", nameof(datagram));
            }
            ushort sequence = BinaryPrimitives.ReadUInt16BigEndian(packet[2..]);
            long index = mediaIndex.Estimate(sequence, initialRollover);
            if (index <= previous || index >= 1L << 48)
            {
                throw new InvalidOperationException("The SRTP packet index must increase without exhausting the key.");
            }
            previous = index;
            mediaIndex.Record(index);
            media.Transform(packet[start..], source, index);
            media.Authenticate(packet, (uint)(index >> 16), datagram[length..]);
            return length + RtpOverhead;
        }

        /// <summary>Protect an RTCP packet or compound report. Return the new datagram length.</summary>
        public int ProtectRtcp(Span<byte> datagram, int length)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(length, datagram.Length - RtcpOverhead);
            if (length < 8 || datagram[0] >> 6 != 2 || BinaryPrimitives.ReadUInt32BigEndian(datagram[4..]) != source)
            {
                throw new ArgumentException("Expected an RTCP report for the configured source.", nameof(datagram));
            }
            if (controlIndex > int.MaxValue)
            {
                throw new InvalidOperationException("The SRTCP index is exhausted. A new key is required.");
            }
            uint index = controlIndex++;
            control.Transform(datagram[8..length], source, index);
            BinaryPrimitives.WriteUInt32BigEndian(datagram[length..], index | 0x80000000u);
            length += sizeof(uint);
            control.Authenticate(datagram[..length], null, datagram[length..]);
            return length + SrtpCipher.TagLength;
        }

        public void Dispose()
        {
            media.Dispose();
            control.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
