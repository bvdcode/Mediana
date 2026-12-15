// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpPacketWriterTests
    {
        [Fact]
        public void WrapsOnlyAfterSuccessfulWritesAndPreservesVp9PictureMarkers()
        {
            RtpPacketWriter writer = new(96, 0x01020304, ushort.MaxValue);
            RtpVp9Packetizer sender = new([0x80, 0x82, 0xc1, 1, 1, 0xc1]);
            Span<byte> buffer = stackalloc byte[64];
            Assert.True(writer.TryWriteVideo(ref sender, uint.MaxValue, buffer, out int written));
            Assert.Equal("80E0FFFFFFFFFFFF010203040C80", Convert.ToHexString(buffer[..written]));
            Assert.Equal(0, writer.NextSequence);
            Assert.True(writer.TryWriteVideo(ref sender, uint.MaxValue, buffer, out written));
            Assert.Equal("80E00000FFFFFFFF010203040C82", Convert.ToHexString(buffer[..written]));
            Assert.False(writer.TryWriteVideo(ref sender, uint.MaxValue, buffer, out written));
            Assert.Equal(0, written);
            Assert.Equal(1, writer.NextSequence);
        }

        [Fact]
        public void AllowsPayloadsInPlaceAndRetainsSequenceOnFailure()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new RtpPacketWriter(128, 0, 0));
            RtpPacketWriter writer = new(8, 0x12345678, 99);
            byte[] buffer = new byte[16];
            Assert.Throws<ArgumentException>(() => writer.WritePacket(new byte[5], 42, false, buffer));
            RtpHevcPacketizer hevc = new(new byte[] { 0, 0, 1, 38, 1, 128, 5, 6 });
            Assert.Throws<ArgumentException>(() => writer.TryWriteVideo(ref hevc, 42, new byte[15], out _));
            Assert.Equal(99, writer.NextSequence);
            "abcd"u8.CopyTo(buffer);
            Assert.Equal(16, writer.WritePacket(buffer.AsSpan(0, 4), 42, false, buffer));
            Assert.Equal("800800630000002A1234567861626364", Convert.ToHexString(buffer));
            Assert.Equal(100, writer.NextSequence);
        }
    }
}
