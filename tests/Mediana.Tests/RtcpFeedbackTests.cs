// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtcpFeedbackTests
    {
        [Fact]
        public void PacksSparseNacksAcrossRolloverAndReadsEveryRequestedSequence()
        {
            ushort[] missing = [65534, 65535, 0, 14, 15, 31, 32];
            Span<RtcpNack> entries = stackalloc RtcpNack[3];
            Assert.Equal(3, RtcpNack.Pack(missing, entries));
            Assert.Equal(new RtcpNack(65534, 0x8003), entries[0]);
            Assert.True(entries[0].Contains(0));
            Assert.False(entries[0].Contains(15));
            Assert.True(entries[1].Contains(15));
            Assert.False(entries[1].Contains(14));
            Assert.Throws<ArgumentException>(() => RtcpNack.Pack(missing, new RtcpNack[2]));
            byte[] wire = new byte[24];
            Assert.Equal(24, RtcpFeedback.WriteNack(1, 2, entries, wire));
            Assert.Equal("81CD00050000000100000002FFFE8003000F800000200000", Convert.ToHexString(wire));
            Assert.True(RtcpPacket.TryRead(wire, out RtcpPacket packet));
            Assert.True(packet.TryGetFeedback(out RtcpFeedback feedback));
            Assert.Equal(RtcpFeedbackKind.GenericNack, feedback.Kind);
            Assert.Equal(1u, feedback.SenderSource);
            Assert.Equal(2u, feedback.MediaSource);
            Assert.Equal(3, feedback.NackCount);
            Assert.Equal(0, feedback.FullIntraRequestCount);
            for (int i = 0; i < entries.Length; i++)
            {
                Assert.Equal(entries[i], feedback.GetNack(i));
            }
            List<ushort> sequences = [];
            foreach (ushort sequence in feedback.LostSequences)
            {
                sequences.Add(sequence);
            }
            Assert.Equal(missing, sequences);
        }

        [Fact]
        public void ReportsAndPictureRequestsCanShareOneDatagram()
        {
            Span<byte> data = stackalloc byte[128];
            data.Fill(0xff);
            int prefix = RtcpPackets.WriteReceiverReport(23, [], "xyz"u8, data);
            int pli = RtcpFeedback.WritePictureLossIndication(23, 345, data[prefix..]);
            int fir = RtcpFeedback.WriteFullIntraRequest(23, [new(345, 255), new(678, 0)], data[(prefix + pli)..]);
            Assert.Equal("81CE00020000001700000159", Convert.ToHexString(data.Slice(prefix, pli)));
            Assert.Equal("84CE0006000000170000000000000159FF000000000002A600000000",
                Convert.ToHexString(data.Slice(prefix + pli, fir)));
            ReadOnlySpan<byte> rest = data[..(prefix + pli + fir)];
            int count = 0;
            while (RtcpPacket.TryRead(rest, out RtcpPacket packet))
            {
                rest = rest[packet.Length..];
                if (!packet.TryGetFeedback(out RtcpFeedback feedback))
                {
                    continue;
                }
                Assert.Equal(23u, feedback.SenderSource);
                Assert.Equal(0, feedback.NackCount);
                Assert.False(feedback.LostSequences.MoveNext());
                if (count == 0)
                {
                    Assert.Equal(RtcpFeedbackKind.PictureLossIndication, feedback.Kind);
                    Assert.Equal(345u, feedback.MediaSource);
                }
                else
                {
                    Assert.Equal(RtcpFeedbackKind.FullIntraRequest, feedback.Kind);
                    Assert.Equal(0u, feedback.MediaSource);
                    Assert.Equal(2, feedback.FullIntraRequestCount);
                    Assert.Equal(new RtcpFullIntraRequest(345, 255), feedback.GetFullIntraRequest(0));
                    Assert.Equal(new RtcpFullIntraRequest(678, 0), feedback.GetFullIntraRequest(1));
                }
                count++;
            }
            Assert.Equal(2, count);
            Assert.True(rest.IsEmpty);
        }

        [Fact]
        public void IgnoresFirReservedBitsAndExcludesRtcpPadding()
        {
            byte[] wire = Convert.FromHexString("A4CE0005000000170000000000000159FF11223300000004");
            Assert.True(RtcpPacket.TryRead(wire, out RtcpPacket packet));
            Assert.True(packet.TryGetFeedback(out RtcpFeedback feedback));
            Assert.Equal(1, feedback.FullIntraRequestCount);
            Assert.Equal(new RtcpFullIntraRequest(345, 255), feedback.GetFullIntraRequest(0));
            Assert.Equal(wire.Length, packet.Length);
        }

        [Theory]
        [InlineData("81CD000100000017")]
        [InlineData("81CD00020000001700000001")]
        [InlineData("81CE0003000000170000000100000000")]
        [InlineData("84CE0003000000170000000000000000")]
        [InlineData("84CE000400000017000000010000000100000000")]
        [InlineData("8FCD0003000000170000000100000000")]
        public void DoesNotInterpretMalformedOrUnknownFeedback(string hex)
        {
            byte[] bytes = Convert.FromHexString(hex);
            Assert.False(RtcpPacket.TryRead(bytes, out RtcpPacket packet) && packet.TryGetFeedback(out _));
        }

        [Fact]
        public void RejectsEmptyRequestsOrPacketsBeyondTheRtcpLengthField()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => RtcpFeedback.WriteNack(1, 2, [], new byte[64]));
            Assert.Throws<ArgumentOutOfRangeException>(() => RtcpFeedback.WriteFullIntraRequest(1, [], new byte[64]));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                RtcpFeedback.WriteNack(1, 2, new RtcpNack[65534], new byte[262148]));
        }
    }
}
