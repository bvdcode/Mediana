// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtcpPacketTests
    {
        [Fact]
        public void ParsesIndependentCompoundSenderReportWithNegativeLossAndPaddedGoodbye()
        {
            ReadOnlySpan<byte> bytes = Convert.FromHexString((
                "81C8000C 01020304 E314159265358979 FFFFFFF0 00000005 00001000 " +
                "0A0B0C0D 00FFFFFE 00010005 00000080 12345678 00008000 " +
                "82CA0007 01020304 0103414243000000 0A0B0C0D 020161010361626300000000 " +
                "A2CB0003 01020304 0A0B0C0D 00000004").Replace(" ", "", StringComparison.Ordinal));
            Assert.True(RtcpPacket.TryRead(bytes, out RtcpPacket packet));
            Assert.Equal(52, packet.Length);
            Assert.True(packet.TryGetSenderReport(out RtcpSenderReport sender));
            Assert.Equal(new RtcpSenderReport(0x01020304, 0xE314159265358979, 0xFFFFFFF0, 5, 4096), sender);
            Assert.Equal(1, packet.ReportCount);
            Assert.Equal(new RtcpReceptionReport(0x0A0B0C0D, 0, -2, 65541, 128, 0x12345678, 32768), packet.GetReport(0));
            Assert.True(RtcpPacket.TryRead(bytes[packet.Length..], out RtcpPacket names));
            Assert.True(names.TryGetCanonicalName(0x01020304, out ReadOnlySpan<byte> first));
            Assert.True(first.SequenceEqual("ABC"u8));
            Assert.True(names.TryGetCanonicalName(0x0A0B0C0D, out ReadOnlySpan<byte> second));
            Assert.True(second.SequenceEqual("abc"u8));
            Assert.False(names.TryGetCanonicalName(123, out _));
            Assert.True(RtcpPackets.ContainsGoodbye(bytes, 0x0A0B0C0D));
            Assert.False(RtcpPackets.ContainsGoodbye(bytes, 42));
        }

        [Fact]
        public void SenderCountersIncludeOnlySuccessfullyEmittedPayloads()
        {
            RtpPacketWriter writer = new(96, 77, ushort.MaxValue);
            byte[] data = new byte[96];
            writer.WritePacket("abcd"u8, 45, false, data);
            Assert.Throws<ArgumentException>(() => writer.WritePacket(new byte[96], 46, false, data));
            RtpVp9Packetizer sender = new([0x80, 0x82, 0xc1, 1, 1, 0xc1]);
            while (writer.TryWriteVideo(ref sender, 50, data, out _)) { }

            RtcpSenderReport report = writer.CreateSenderReport(1UL << 32, 100);
            Assert.Equal(new RtcpSenderReport(77, 1UL << 32, 100, 3, 8), report);
            Array.Fill(data, (byte)0xff);
            int length = RtcpPackets.WriteSenderReport(report, [], "abc"u8, data);
            Assert.Equal(44, length);
            Assert.Equal("80C800060000004D000000010000000000000064000000030000000881CA00030000004D0103616263000000",
                Convert.ToHexString(data.AsSpan(0, length)));
            Assert.Equal(0xff, data[length]);
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(1, 5)]
        [InlineData(31, 255)]
        public void WritesAllReportBlocksAndAlignsSourceDescription(int count, int nameLength)
        {
            RtcpReceptionReport[] reports = [.. Enumerable.Range(0, count)
                .Select(i => new RtcpReceptionReport((uint)i, 123, i % 2 == 0 ? -8388608 : 8388607, 42, 43, 44, 45))];
            byte[] name = Enumerable.Repeat((byte)'x', nameLength).ToArray();
            int capacity = 8 + count * 24 + (nameLength + 14) / 4 * 4;
            byte[] storage = new byte[capacity];
            Array.Fill(storage, (byte)0xff);
            Assert.Throws<ArgumentOutOfRangeException>(() => RtcpPackets.WriteReceiverReport(0, reports, name, storage.AsSpan(1)));
            Assert.Equal(capacity, RtcpPackets.WriteReceiverReport(42, reports, name, storage));
            Assert.True(RtcpPacket.TryRead(storage, out RtcpPacket receiver));
            Assert.Equal(42u, receiver.Reporter);
            Assert.False(receiver.TryGetSenderReport(out _));
            Assert.Equal(count, receiver.ReportCount);
            for (int i = 0; i < count; i++)
            {
                Assert.Equal(reports[i], receiver.GetReport(i));
            }
            Assert.True(RtcpPacket.TryRead(storage.AsSpan(receiver.Length), out RtcpPacket description));
            Assert.True(description.TryGetCanonicalName(42, out ReadOnlySpan<byte> actual));
            Assert.True(actual.SequenceEqual(name));
            Assert.Equal(capacity, receiver.Length + description.Length);
        }

        [Fact]
        public void RejectsUnrepresentableReportFields()
        {
            byte[] data = new byte[2048];
            Assert.Throws<ArgumentOutOfRangeException>(() => RtcpPackets.WriteReceiverReport(0, [], [], data));
            Assert.Throws<ArgumentOutOfRangeException>(() => RtcpPackets.WriteReceiverReport(0, [], new byte[256], data));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                RtcpPackets.WriteSenderReport(default, new RtcpReceptionReport[32], "a"u8, data));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                RtcpPackets.WriteReceiverReport(0, [new(1, 0, 8388608, 0, 0, 0, 0)], "a"u8, data));
        }

        [Theory]
        [InlineData("80C8")]
        [InlineData("40C9000100000001")]
        [InlineData("80C8000100000001")]
        [InlineData("81C9000100000001")]
        [InlineData("81CB000200000001")]
        [InlineData("A1CB000100000004")]
        [InlineData("A1CB00020000000100000000")]
        [InlineData("A1CB00020000000100000004FFFF0004")]
        public void RejectsInvalidFramingAndTruncatedBlocks(string hex)
        {
            byte[] data = Convert.FromHexString(hex);
            Assert.False(RtcpPacket.TryRead(data, out _));
            Assert.False(RtcpPackets.ContainsGoodbye(data, 1));
        }

        [Theory]
        [InlineData("81CA00020000000101FF0000")]
        [InlineData("81CA00020000000101020102")]
        [InlineData("81CA00020000000101000000")]
        public void IgnoresIncompleteSourceDescriptions(string hex)
        {
            Assert.True(RtcpPacket.TryRead(Convert.FromHexString(hex), out RtcpPacket packet));
            Assert.False(packet.TryGetCanonicalName(1, out _));
        }

        [Fact]
        public void MapsTimestampsOnBothSidesOfRtpAndNtpWrap()
        {
            RtcpSenderReport report = new(42, 1UL << 31, 10, 0, 0);
            Assert.Equal(3UL << 31, report.GetNtpTimestamp(8000 + 10, 8000));
            Assert.Equal(ulong.MaxValue - (1UL << 31) + 1, report.GetNtpTimestamp(unchecked((uint)(10 - 90000)), 90000));
            Assert.Throws<InvalidOperationException>(() => default(RtcpSenderReport).GetNtpTimestamp(10, 8000));
            Assert.Throws<ArgumentOutOfRangeException>(() => report.GetNtpTimestamp(10, 0));
        }
    }
}
