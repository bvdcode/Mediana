// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class SrtpProfileTests
    {
        private const uint Source = 0xcafebabe;

        // RFC 3711, 6188 and 7714. Consecutive master key and salt bytes starting at zero, first control index 1.
        [Theory]
        [InlineData("AES_CM_128_HMAC_SHA1_80", 16, 14,
            "8060fff0b7e20d38cafebabeb2c38dd9a281d8111b00ae5c50e9420b7d1036ca4866e3234aee",
            "80c80006cafebabee5eec3ef53f24f33699e2248b806593e1dabb5fe80000001164e6d5f8c80c69c20b1")]
        [InlineData("AES_CM_128_HMAC_SHA1_32", 16, 14,
            "8060fff0b7e20d38cafebabeb2c38dd9a281d8111b00ae5c50e9420b7d1036ca",
            "80c80006cafebabee5eec3ef53f24f33699e2248b806593e1dabb5fe80000001164e6d5f8c80c69c20b1")]
        [InlineData("AES_192_CM_HMAC_SHA1_80", 24, 14,
            "8060fff0b7e20d38cafebabe0745bfd03f0d322de79fcdefe4ce84a8c8b0086dc7b3eb9b4763",
            "80c80006cafebabe6f8cfe3978bfd73e01ebc5135ade16a8cfede367800000016a2eb5735764224dbf90")]
        [InlineData("AES_192_CM_HMAC_SHA1_32", 24, 14,
            "8060fff0b7e20d38cafebabe0745bfd03f0d322de79fcdefe4ce84a8c8b0086d",
            "80c80006cafebabe6f8cfe3978bfd73e01ebc5135ade16a8cfede367800000016a2eb5735764224dbf90")]
        [InlineData("AES_256_CM_HMAC_SHA1_80", 32, 14,
            "8060fff0b7e20d38cafebabeb9586a7ac7416a10e428fc89bdcb9246b87b190d64750713df2e",
            "80c80006cafebabef7b317c702dcfcf84ac027c1ef3f766dddbe8ebd8000000148f2ddb78c4a78a2c373")]
        [InlineData("AES_256_CM_HMAC_SHA1_32", 32, 14,
            "8060fff0b7e20d38cafebabeb9586a7ac7416a10e428fc89bdcb9246b87b190d",
            "80c80006cafebabef7b317c702dcfcf84ac027c1ef3f766dddbe8ebd8000000148f2ddb78c4a78a2c373")]
        [InlineData("AEAD_AES_128_GCM", 16, 12,
            "8060fff0b7e20d38cafebabe2cc828bb63b193d946e6db97373f7d8f02af634d6790758d014a3dee8e183b73",
            "80c80006cafebabea8939ef6d5912a1b7cec7b238650e654ae89e6958d4bdef345de04a7c77348c06f349e6280000001")]
        [InlineData("AEAD_AES_256_GCM", 32, 12,
            "8060fff0b7e20d38cafebabea18ada0a1fdcfe3ac6da37a13ed296964b6e6c0fe8e273bd2e14e70e96986a33",
            "80c80006cafebabedaf08481c5554bdcaaacdb94f95a63aa8d0d4a1ef4770aa1a3e30e46e7b1c22b95a3005680000001")]
        [InlineData("F8_128_HMAC_SHA1_80", 16, 14,
            "8060fff0b7e20d38cafebabee696f3b6ded4e5ee6001f8033720fb0ddc546652459aa27893ca",
            "80c80006cafebabec22d2442746fd34a43db3c6feedcb4f7e48141c28000000120298902f2daac4031fa")]
        public void MatchesBothMediaAndControl(string name, int keyBytes, int saltBytes, string media, string control)
        {
            Assert.True(SrtpProtectionProfile.TryParse(name, out SrtpProtectionProfile? profile));
            Assert.Equal(name, profile.Name);
            Assert.Equal(keyBytes, profile.MasterKeyLength);
            Assert.Equal(saltBytes, profile.MasterSaltLength);
            byte[] key = Enumerable.Range(0, keyBytes).Select(i => (byte)i).ToArray();
            byte[] salt = Enumerable.Range(keyBytes, saltBytes).Select(i => (byte)i).ToArray();
            Assert.Throws<ArgumentException>(() => new SrtpSender(profile, Source, key[..^1], salt));
            Assert.Throws<ArgumentException>(() => new SrtpReceiver(profile, Source, key, salt[..^1]));
            using SrtpSender sender = new(profile, Source, key, salt);
            using SrtpReceiver receiver = new(profile, Source, key, salt);
            Assert.Same(profile, sender.Profile);
            Assert.Same(profile, receiver.Profile);
            Check(Convert.FromHexString("8060fff0b7e20d38cafebabe0f3a6590bbe6113c6792bde8133e6994"),
                Convert.FromHexString(media), false, sender, receiver);
            Check(Convert.FromHexString("80c80006cafebabe638eb9e40f3a6590bbe6113c6792bde8133e6994"),
                Convert.FromHexString(control), true, sender, receiver);
        }

        private static void Check(byte[] plain, byte[] expected, bool control, SrtpSender sender, SrtpReceiver receiver)
        {
            int overhead = control ? sender.Profile.RtcpOverhead : sender.Profile.RtpOverhead;
            Assert.Equal(plain.Length + overhead, expected.Length);
            byte[] packet = new byte[expected.Length + 3];
            Array.Fill(packet, (byte)0xcc);
            plain.CopyTo(packet, 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => Protect(packet.AsSpan(0, expected.Length - 1)));
            if (control)
            {
                Protect(packet.ToArray());
            }
            Assert.Equal(expected.Length, Protect(packet));
            Assert.Equal(expected, packet[..expected.Length]);
            Assert.All(packet[expected.Length..], value => Assert.Equal(0xcc, value));
            for (int i = 0; i < expected.Length; i++)
            {
                byte[] damaged = expected.ToArray();
                damaged[i] ^= 1;
                byte[] copy = damaged.ToArray();
                Assert.False(Unprotect(damaged, out int count));
                Assert.Equal(0, count);
                Assert.Equal(copy, damaged);
                Assert.False(Unprotect(expected.AsSpan(0, i), out _));
            }
            Assert.True(Unprotect(packet.AsSpan(0, expected.Length), out int length));
            Assert.Equal(plain.Length, length);
            Assert.Equal(plain, packet[..length]);
            Assert.False(Unprotect(expected, out _));

            int Protect(Span<byte> buffer) => control
                ? sender.ProtectRtcp(buffer, plain.Length)
                : sender.ProtectRtp(buffer, plain.Length);

            bool Unprotect(Span<byte> buffer, out int count) => control
                ? receiver.TryUnprotectRtcp(buffer, out count)
                : receiver.TryUnprotectRtp(buffer, out count);
        }

        [Fact]
        public void UnknownSuitesDoNotSelectTheDefault()
        {
            Assert.False(SrtpProtectionProfile.TryParse("AES_CM_128_HMAC_SHA1_64", out SrtpProtectionProfile? profile));
            Assert.Null(profile);
            Assert.Throws<ArgumentNullException>(() => new SrtpReceiver(null!, Source, new byte[16], new byte[14]));
        }
    }
}
