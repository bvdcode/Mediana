// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class SrtpAesGcmTests
    {
        private const uint Source = 0x10203040;

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2048)]
        [InlineData(2049)]
        [InlineData(64000)]
        public void OnlyAuthenticatedPacketsAdvanceAcrossRollover(int bytes)
        {
            SrtpProtectionProfile profile = SrtpProtectionProfile.AeadAes256Gcm;
            byte[] key = RandomNumberGenerator.GetBytes(profile.MasterKeyLength);
            byte[] salt = RandomNumberGenerator.GetBytes(profile.MasterSaltLength);
            using SrtpSender sender = new(profile, Source, key, salt, 0x10203);
            using SrtpReceiver receiver = new(profile, Source, key, salt, 0x10203);
            RtpPacketWriter writer = new(96, Source, 65534) { Transport = new(5, 17) };
            byte[] payload = RandomNumberGenerator.GetBytes(bytes);
            byte[][] packets = new byte[4][];
            for (int i = 0; i < packets.Length; i++)
            {
                int size = writer.HeaderBytes + bytes;
                byte[] packet = packets[i] = new byte[size + profile.RtpOverhead];
                Assert.Equal(size, writer.WritePacket(payload, (uint)i * 160, true, packet));
                Assert.Equal(packet.Length, sender.ProtectRtp(packet, size));
            }

            foreach (int i in new[] { 0, 2, 1, 3 })
            {
                byte[] damaged = packets[i].ToArray();
                damaged[writer.HeaderBytes - 1] ^= 1;
                byte[] before = damaged.ToArray();
                Assert.False(receiver.TryUnprotectRtp(damaged, out int failed));
                Assert.Equal(0, failed);
                Assert.Equal(before, damaged);
                byte[] original = packets[i].ToArray();
                Assert.True(receiver.TryUnprotectRtp(original, out int size));
                Assert.True(RtpPacket.TryParse(original.AsMemory(0, size), out RtpPacket packet));
                Assert.Equal(unchecked((ushort)(65534 + i)), packet.Sequence);
                Assert.Equal((uint)i * 160, packet.Timestamp);
                Assert.True(packet.Payload.Span.SequenceEqual(payload));
                Assert.False(receiver.TryUnprotectRtp(packets[i], out _));
            }
            Assert.Equal(packets.Length, receiver.AuthenticationFailures);
        }

        [Fact]
        public void RtcpAuthenticatesTheFinalIndexAndRefusesAnUnencryptedReport()
        {
            SrtpProtectionProfile profile = SrtpProtectionProfile.AeadAes128Gcm;
            byte[] key = RandomNumberGenerator.GetBytes(profile.MasterKeyLength);
            byte[] salt = RandomNumberGenerator.GetBytes(profile.MasterSaltLength);
            using SrtpSender sender = new(profile, Source, key, salt);
            using SrtpReceiver receiver = new(profile, Source, key, salt);
            byte[] clear = Convert.FromHexString("80c9000110203040");
            byte[] report = new byte[clear.Length + profile.RtcpOverhead];
            clear.CopyTo(report, 0);
            Assert.Equal(report.Length, sender.ProtectRtcp(report, clear.Length));
            Assert.Equal(0x80000000u, BinaryPrimitives.ReadUInt32BigEndian(report.AsSpan(^4)));
            byte[] damaged = report.ToArray();
            damaged[^1]++;
            Assert.False(receiver.TryUnprotectRtcp(damaged, out _));
            Assert.Equal(1, receiver.AuthenticationFailures);
            damaged[^4] = 0;
            Assert.False(receiver.TryUnprotectRtcp(damaged, out _));
            Assert.Equal(1, receiver.AuthenticationFailures);
            Assert.True(receiver.TryUnprotectRtcp(report, out int size));
            Assert.Equal(clear, report[..size]);
            Assert.False(receiver.TryUnprotectRtcp(report, out _));
        }
    }
}
