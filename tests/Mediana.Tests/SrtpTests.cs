// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class SrtpTests
    {
        private const uint Source = 0xcafebabe;
        private static readonly byte[] Key = Convert.FromHexString("e1f97a0d3e018be0d64fa32c06de4139");
        private static readonly byte[] Salt = Convert.FromHexString("0ec675ad498afeebb6960b3aabe6");

        [Theory]
        [InlineData(false, "800f1234decafbadcafebabeabababababababababababababababab",
            "800f1234decafbadcafebabe4e55dc4ce79978d88ca4d215949d2402b78d6acc99ea179b8dbb")]
        [InlineData(true, "81c8000bcafebabeabababababababababababababababab",
            "81c8000bcafebabe7128035be487b9bdbef89041f977a5a880000001993e08cd54d6c1230798")]
        public void MatchesLibSrtpAndAuthenticatesBeforeAdvancing(bool control, string original, string reference)
        {
            using SrtpSender sender = new(Source, Key, Salt);
            using SrtpReceiver receiver = new(Source, Key, Salt);
            byte[] clear = Convert.FromHexString(original);
            byte[] expected = Convert.FromHexString(reference);
            byte[] datagram = new byte[expected.Length];
            clear.CopyTo(datagram, 0);
            if (control)
            {
                byte[] first = datagram.ToArray();
                sender.ProtectRtcp(first, clear.Length);
                Assert.Equal(0x80000000u, BinaryPrimitives.ReadUInt32BigEndian(first.AsSpan(clear.Length)));
                Assert.True(receiver.TryUnprotectRtcp(first, out _));
            }
            int size = control ? sender.ProtectRtcp(datagram, clear.Length) : sender.ProtectRtp(datagram, clear.Length);
            Assert.Equal(expected.Length, size);
            Assert.Equal(expected, datagram);
            for (int i = 0; i < datagram.Length; i++)
            {
                datagram[i] ^= 1;
                byte[] corrupted = datagram.ToArray();
                Assert.False(Receive(datagram, out int bytes));
                Assert.Equal(0, bytes);
                Assert.Equal(corrupted, datagram);
                datagram[i] ^= 1;
                Assert.False(Receive(datagram.AsSpan(0, i), out _));
            }
            Assert.True(Receive(datagram, out int length));
            Assert.Equal(clear.Length, length);
            Assert.Equal(clear, datagram[..length]);
            Assert.False(Receive(expected, out _));

            bool Receive(Span<byte> packet, out int count) => control
                ? receiver.TryUnprotectRtcp(packet, out count)
                : receiver.TryUnprotectRtp(packet, out count);
        }

        [Fact]
        public void RolloverAndDelayedPacketsUseTheAuthenticatedIndex()
        {
            using SrtpSender sender = new(Source, Key, Salt, 4);
            using SrtpReceiver receiver = new(Source, Key, Salt, 4);
            byte[][] packets = new byte[71][];
            for (int i = 0; i < packets.Length; i++)
            {
                byte[] packet = CreatePacket(unchecked((ushort)(65532 + i)), 32);
                sender.ProtectRtp(packet, 32);
                packets[i] = packet;
            }
            foreach (int i in new[] { 0, 1, 4, 3, 2, 70, 7 })
            {
                Assert.True(receiver.TryUnprotectRtp(packets[i].ToArray(), out int length));
                Assert.Equal(32, length);
                Assert.False(receiver.TryUnprotectRtp(packets[i], out _));
            }
            Assert.False(receiver.TryUnprotectRtp(packets[6], out _));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(16)]
        [InlineData(2047)]
        [InlineData(2048)]
        [InlineData(2049)]
        [InlineData(64000)]
        public void ExtensionAndContributingSourcesAreVisibleAndPaddingIsEncrypted(int payload)
        {
            using SrtpSender sender = new(Source, Key, Salt);
            using SrtpReceiver receiver = new(Source, Key, Salt);
            int length = payload + 24 + 3;
            byte[] packet = CreatePacket(65535, length);
            packet[0] = 0xb1;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(18), 1);
            packet[length - 1] = 3;
            byte[] original = packet[..length];
            Assert.Equal(packet.Length, sender.ProtectRtp(packet, length));
            Assert.Equal(original[..24], packet[..24]);
            Assert.NotEqual(original[24..], packet[24..length]);
            Assert.True(receiver.TryUnprotectRtp(packet, out int bytes));
            Assert.Equal(original, packet[..bytes]);
            Assert.True(RtpPacket.TryParse(packet.AsMemory(0, bytes), out RtpPacket parsed));
            Assert.Equal(payload, parsed.Payload.Length);
        }

        [Theory]
        [InlineData("AES_CM_128_HMAC_SHA1_80")]
        [InlineData("F8_128_HMAC_SHA1_80")]
        public void MixedPacketSizesAndReorderingDoNotChangeTheKeystream(string suite)
        {
            Assert.True(SrtpProtectionProfile.TryParse(suite, out SrtpProtectionProfile? profile));
            using SrtpSender sender = new(profile, Source, Key, Salt);
            using SrtpReceiver receiver = new(profile, Source, Key, Salt);
            int[] lengths = [32, 76, 77, 13, 252, 253, 32, 2061, 56, 12, 76, 32, 64000, 4096];
            byte[][] clear = new byte[lengths.Length][];
            byte[][] packets = new byte[lengths.Length][];
            for (int i = 0; i < lengths.Length; i++)
            {
                byte[] packet = CreatePacket(unchecked((ushort)(65530 + i)), lengths[i]);
                clear[i] = packet[..lengths[i]];
                sender.ProtectRtp(packet, lengths[i]);
                packets[i] = packet;
            }
            foreach (int i in new[] { 0, 3, 1, 2, 6, 8, 4, 5, 11, 7, 9, 10, 13, 12 })
            {
                Assert.True(receiver.TryUnprotectRtp(packets[i], out int length));
                Assert.Equal(clear[i], packets[i][..length]);
            }
        }

        [Fact]
        public void RejectsKeyExhaustionReuseAndWrongSource()
        {
            using SrtpSender sender = new(Source, Key, Salt, uint.MaxValue);
            byte[] packet = CreatePacket(65535, 24);
            packet[8] ^= 1;
            Assert.Throws<ArgumentException>(() => sender.ProtectRtp(packet, 24));
            packet[8] ^= 1;
            Assert.Throws<ArgumentOutOfRangeException>(() => sender.ProtectRtp(packet, 25));
            sender.ProtectRtp(packet, 24);
            Assert.Throws<InvalidOperationException>(() => sender.ProtectRtp(CreatePacket(65535, 24), 24));
            Assert.Throws<InvalidOperationException>(() => sender.ProtectRtp(CreatePacket(0, 24), 24));
        }

        private static byte[] CreatePacket(ushort sequence, int size)
        {
            byte[] packet = new byte[size + SrtpSender.RtpOverhead];
            packet[0] = 0x80;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), sequence);
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), Source);
            RandomNumberGenerator.Fill(packet.AsSpan(12, size - 12));
            return packet;
        }
    }
}
