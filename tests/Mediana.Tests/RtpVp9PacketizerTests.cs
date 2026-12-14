// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpVp9PacketizerTests
    {
        [Theory]
        [InlineData("8201", "0C8201")]
        [InlineData("8601", "4C8601")]
        [InlineData("8400", "4C8400")]
        [InlineData("8480", "0C8480")]
        [InlineData("88", "4C88")]
        [InlineData("B101", "0CB101")]
        [InlineData("B240", "0CB240")]
        [InlineData("B300", "4CB300")]
        [InlineData("B400", "4CB400")]
        public void PredictionUsesCodedReferenceFlagsAcrossProfiles(string coded, string expected)
        {
            RtpVp9Packetizer sender = new(Convert.FromHexString(coded));
            Span<byte> output = stackalloc byte[8];
            Assert.True(sender.TryWritePayload(output, out int length, out bool marker));
            Assert.True(marker);
            Assert.Equal(expected, Convert.ToHexString(output[..length]));
            Assert.False(sender.TryWritePayload(output, out length, out marker));
            Assert.Equal(0, length);
            Assert.False(marker);
        }

        [Fact]
        public void SuperframeSeparatesHiddenPicturesStripsIndexAndWrapsIds()
        {
            ReadOnlySpan<byte> coded = [0x84, 0, 1, 0x86, 2, 0xc1, 3, 2, 0xc1];
            RtpVp9Packetizer sender = new(coded, 32767);
            Span<byte> output = stackalloc byte[5];
            Assert.True(sender.TryWritePayload(output, out int length, out bool marker));
            Assert.False(marker);
            Assert.Equal("C8FFFF8400", Convert.ToHexString(output[..length]));
            Assert.Equal((ushort)32767, sender.PictureId);
            Assert.True(sender.TryWritePayload(output, out length, out marker));
            Assert.True(marker);
            Assert.Equal("C4FFFF01", Convert.ToHexString(output[..length]));
            Assert.Equal((ushort)0, sender.PictureId);
            Assert.True(sender.TryWritePayload(output, out length, out marker));
            Assert.True(marker);
            Assert.Equal("CC80008602", Convert.ToHexString(output[..length]));
            Assert.Equal((ushort)1, sender.PictureId);
            Assert.False(sender.TryWritePayload(output, out _, out _));
        }

        [Fact]
        public void RefusesBrokenIndexesMultipleDisplayTimesAndInvalidPacketSizes()
        {
            Assert.Throws<InvalidDataException>(() => new RtpVp9Packetizer([]));
            Assert.Throws<InvalidDataException>(() => new RtpVp9Packetizer([0x84]));
            Assert.Throws<InvalidDataException>(() => new RtpVp9Packetizer([0x86, 0xc0, 2, 0xc0]));
            Assert.Throws<ArgumentException>(() => new RtpVp9Packetizer([0x82, 0x86, 0xc1, 1, 1, 0xc1]));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RtpVp9Packetizer([0x82], 32768));
            Assert.Throws<ArgumentException>(() => new RtpVp9Packetizer([0x82], 1).TryWritePayload(new byte[3], out _, out _));
        }
    }
}
