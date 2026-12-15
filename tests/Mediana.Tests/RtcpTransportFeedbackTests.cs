// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtcpTransportFeedbackTests
    {
        [Fact]
        public void ReadsUnsignedShortAndSignedLongDeltasInSequenceOrder()
        {
            byte[] wire = Convert.FromHexString("AFCD00070000007B000001C8FFFE0007FFFFFEFFD1A5C8FFFFFD0100000C0002");
            RtcpTransportStatus[] expected =
            [
                RtcpTransportStatus.WithDelta(65534, 200),
                RtcpTransportStatus.Missing(65535),
                RtcpTransportStatus.WithDelta(0, 255),
                RtcpTransportStatus.WithDelta(1, -3),
                RtcpTransportStatus.WithDelta(2, 256),
                RtcpTransportStatus.WithDelta(3, 0),
                RtcpTransportStatus.WithDelta(4, 12)
            ];
            Assert.True(RtcpPacket.TryRead(wire, out RtcpPacket packet));
            Assert.Equal(32, packet.Length);
            Assert.False(packet.TryGetFeedback(out _));
            Assert.True(packet.TryGetTransportFeedback(out RtcpTransportFeedback feedback));
            Assert.Equal(123u, feedback.SenderSource);
            Assert.Equal(456u, feedback.MediaSource);
            Assert.Equal(65534, feedback.BaseSequence);
            Assert.Equal(0xfffffeu, feedback.ReferenceTime);
            Assert.Equal(255, feedback.FeedbackCount);
            Assert.True(feedback.IncludesTimestamps);
            Verify(feedback, expected);
            byte[] result = new byte[wire.Length];
            Assert.Equal(result.Length, RtcpTransportFeedback.Write(123, 456, 0xfffffe, 255, expected, result));
            Assert.Equal(wire, result);
        }

        [Fact]
        public void HandlesAllFourAlignmentCasesAndTheLastPacketOfACompound()
        {
            byte[] wire = new byte[128];
            for (int i = 1; i <= 4; i++)
            {
                int prefix = RtcpPackets.WriteReceiverReport(11, [], "twcc"u8, wire);
                RtcpTransportStatus[] input = [.. Enumerable.Range(0, i).Select(j => RtcpTransportStatus.WithDelta((ushort)j, 63))];
                int length = RtcpTransportFeedback.Write(11, 22, 12, 254, input, wire.AsSpan(prefix));
                Assert.True(RtcpPacket.TryRead(wire.AsSpan(0, prefix + length), out RtcpPacket first));
                Assert.False(first.TryGetTransportFeedback(out _));
                Assert.True(RtcpPacket.TryRead(wire.AsSpan(first.Length, prefix + length - first.Length), out RtcpPacket description));
                Assert.True(description.TryGetCanonicalName(11, out ReadOnlySpan<byte> name));
                Assert.True(name.SequenceEqual("twcc"u8));
                Assert.Equal(prefix, first.Length + description.Length);
                Span<byte> data = wire.AsSpan(prefix, length);
                Assert.True(RtcpPacket.TryRead(data, out RtcpPacket last));
                Assert.True(last.TryGetTransportFeedback(out RtcpTransportFeedback feedback));
                Verify(feedback, input);
                if ((data[0] & 32) != 0)
                {
                    Assert.False(RtcpPacket.TryRead(wire.AsSpan(prefix, length + 4), out _));
                    data[0] &= 0xdf;
                    data[^1] = 0;
                    Assert.True(RtcpPacket.TryRead(data, out last));
                    Assert.True(last.TryGetTransportFeedback(out feedback));
                    Verify(feedback, input);
                }
            }
        }

        [Fact]
        public void SplitsLongRunsAtThirteenBitsAndRespectsTheSequenceSpace()
        {
            RtcpTransportStatus[] input = new RtcpTransportStatus[ushort.MaxValue];
            for (int i = 0; i < input.Length; i++)
            {
                ushort sequence = unchecked((ushort)(i + 50000));
                input[i] = i switch
                {
                    < 10000 => RtcpTransportStatus.Missing(sequence),
                    < 36000 => RtcpTransportStatus.WithDelta(sequence, short.MinValue),
                    < 42000 => RtcpTransportStatus.WithDelta(sequence, short.MaxValue),
                    _ => RtcpTransportStatus.WithDelta(sequence, 128)
                };
            }
            byte[] bytes = new byte[input.Length * 2];
            int length = RtcpTransportFeedback.Write(1, 2, 0, 0, input, bytes);
            Assert.Equal(0x1fff, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(20)));
            Assert.Equal(0x0711, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(22)));
            Assert.Equal(0x5fff, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(24)));
            Assert.True(RtcpPacket.TryRead(bytes.AsSpan(0, length), out RtcpPacket packet));
            Assert.True(packet.TryGetTransportFeedback(out RtcpTransportFeedback feedback));
            Verify(feedback, input);
        }

        [Fact]
        public void RequiresAnExplicitUntimedRequestForOmittedDeltas()
        {
            RtcpTransportStatus[] statuses = [.. Enumerable.Range(0, 24).Select(i =>
                i % 2 == 0 ? RtcpTransportStatus.WithoutTime((ushort)i) : RtcpTransportStatus.Missing((ushort)i))];
            byte[] bytes = new byte[24];
            Assert.Equal(24, RtcpTransportFeedback.Write(1, 2, 0, 0, statuses, bytes, includeTimestamps: false));
            Assert.Equal("AAAAAAA0", Convert.ToHexString(bytes.AsSpan(20)));
            Assert.True(RtcpPacket.TryRead(bytes, out RtcpPacket packet));
            Assert.False(packet.TryGetTransportFeedback(out _));
            Assert.True(packet.TryGetTransportFeedback(out RtcpTransportFeedback feedback, includeTimestamps: false));
            Assert.False(feedback.IncludesTimestamps);
            Verify(feedback, statuses);
            Assert.Throws<ArgumentException>(() => RtcpTransportFeedback.Write(1, 2, 0, 0, statuses, bytes));
        }

        [Theory]
        [InlineData("8FCD00050000000100000002000100000000000000010000")]
        [InlineData("8FCD00050000000100000002000100010000000000000000")]
        [InlineData("8FCD00050000000100000002000100010000000000020000")]
        [InlineData("8FCD00050000000100000002000100010000000060010000")]
        [InlineData("8FCD000500000001000000020001000100000000F0000000")]
        [InlineData("8FCD0005000000010000000200010001000000002001FFAA")]
        [InlineData("AFCD0005000000010000000200010001000000004001FF01")]
        [InlineData("8FCD00050000000100000002000100050000000020050000")]
        [InlineData("8BCD00050000000100000002000100010000000020010000")]
        public void RejectsMalformedChunksMissingDeltasAndOtherFeedback(string hex)
        {
            byte[] wire = Convert.FromHexString(hex);
            Assert.True(RtcpPacket.TryRead(wire, out RtcpPacket packet));
            Assert.False(packet.TryGetTransportFeedback(out _));
        }

        [Fact]
        public void RejectsNonconsecutiveOrUnrepresentableReports()
        {
            byte[] output = new byte[64];
            Assert.Throws<ArgumentOutOfRangeException>(() => RtcpTransportFeedback.Write(0, 0, 0, 0, [], output));
            Assert.Throws<ArgumentOutOfRangeException>(() => RtcpTransportFeedback.Write(0, 0, 0x1000000, 0,
                [RtcpTransportStatus.Missing(0)], output));
            Assert.Throws<ArgumentException>(() => RtcpTransportFeedback.Write(0, 0, 0, 0,
                [RtcpTransportStatus.Missing(0), RtcpTransportStatus.WithDelta(2, 0)], output));
            Assert.Throws<ArgumentOutOfRangeException>(() => RtcpTransportFeedback.Write(0, 0, 0, 0,
                [RtcpTransportStatus.WithDelta(0, 255)], new byte[23]));
        }

        private static void Verify(RtcpTransportFeedback feedback, RtcpTransportStatus[] expected)
        {
            Assert.Equal(expected.Length, feedback.StatusCount);
            int index = 0;
            foreach (RtcpTransportStatus status in feedback)
            {
                Assert.Equal(expected[index++], status);
            }
            Assert.Equal(expected.Length, index);
        }
    }
}
