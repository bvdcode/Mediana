// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpHevcPacketizerTests
    {
        [Fact]
        public void AggregationUsesMinimumLayerAndTemporalIdsAndLeavesOversizedNalForNextPacket()
        {
            byte[] annexB = [0, 0, 0, 1, 64, 10, 5, 0, 0, 1, 66, 1, 7, 0, 0, 0, 1, 38, 1, 128];
            RtpHevcPacketizer sender = new(annexB);
            Span<byte> output = stackalloc byte[12];
            Assert.True(sender.TryWritePayload(output, out int size, out bool marker));
            Assert.False(marker);
            Assert.Equal(new byte[] { 96, 1, 0, 3, 64, 10, 5, 0, 3, 66, 1, 7 }, output[..size].ToArray());
            Assert.True(sender.TryWritePayload(output, out size, out marker));
            Assert.True(marker);
            Assert.Equal(new byte[] { 38, 1, 128 }, output[..size].ToArray());
            Assert.False(sender.TryWritePayload(output, out size, out marker));
            Assert.False(marker);
            Assert.Equal(0, size);
        }

        [Fact]
        public void FragmentsPreserveLayerAndTemporalIdsAcrossChangingPayloadSizes()
        {
            byte[] accessUnit = [0, 8, 39, 11, 128, 2, 3, 4, 5, 6, 0, 3, 2, 1, 128];
            RtpHevcPacketizer sender = new(accessUnit, 2, aggregate: false);
            Assert.Throws<ArgumentException>(() => sender.TryWritePayload(new byte[3], out _, out _));
            Span<byte> output = stackalloc byte[18];
            Assert.True(sender.TryWritePayload(output[..5], out int size, out bool marker));
            Assert.False(marker);
            Assert.Equal(new byte[] { 99, 11, 0x93, 128, 2 }, output[..size].ToArray());
            Assert.True(sender.TryWritePayload(output[..4], out size, out marker));
            Assert.False(marker);
            Assert.Equal(new byte[] { 99, 11, 0x13, 3 }, output[..size].ToArray());
            Assert.True(sender.TryWritePayload(output, out size, out marker));
            Assert.False(marker);
            Assert.Equal(new byte[] { 99, 11, 0x53, 4, 5, 6 }, output[..size].ToArray());
            Assert.True(sender.TryWritePayload(output, out size, out marker));
            Assert.True(marker);
            Assert.Equal(new byte[] { 2, 1, 128 }, output[..size].ToArray());
        }

        [Theory]
        [InlineData("04600105")]
        [InlineData("03620105")]
        [InlineData("020201")]
        [InlineData("03260080")]
        [InlineData("0326018003600105")]
        public void InvalidInputIsRejectedBeforeTransmission(string hex)
        {
            RtpHevcPacketizer sender = new(Convert.FromHexString(hex), 1);
            Assert.Throws<InvalidDataException>(() => sender.TryWritePayload(new byte[128], out _, out _));
            Assert.Throws<InvalidDataException>(() => sender.TryWritePayload(new byte[128], out _, out _));
        }
    }
}
