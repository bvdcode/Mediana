// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpTransportSequenceTests
    {
        [Theory]
        [InlineData(5, false, "BEDE000151123400")]
        [InlineData(5, true, "1000000105021234")]
        [InlineData(245, false, "10000001F5021234")]
        public void ReadsAndWritesNegotiatedElementsAndKeepsPayloadCounters(byte id, bool extended, string expected)
        {
            RtpPacketWriter writer = new(96, 14, 78) { Transport = new(id, 0x1234, extended) };
            Assert.Equal(20, writer.HeaderBytes);
            byte[] data = new byte[64];
            Array.Fill(data, (byte)0xff);
            Assert.Equal(24, writer.WritePacket("data"u8, 151, true, data));
            Assert.Equal(expected, Convert.ToHexString(data.AsSpan(12, 8)));
            Assert.True(RtpPacket.TryParse(data.AsMemory(0, 24), out RtpPacket packet));
            Assert.Equal(78, packet.Sequence);
            Assert.True(packet.Marker);
            Assert.True(packet.Payload.Span.SequenceEqual("data"u8));
            Assert.True(RtpTransportSequence.TryRead(packet, id, out RtpTransportSequence sequence));
            Assert.Equal(new RtpTransportSequence(0x1234), sequence);
            Assert.Equal(sequence.Sequence, writer.LastTransportSequence);
            Assert.Equal(4u, writer.CreateSenderReport(0, 0).OctetCount);
        }

        [Theory]
        [InlineData("BEDE000200120102030041AB", 1, "010203")]
        [InlineData("BEDE000200120102030041AB", 4, null)]
        [InlineData("BEDE0002F512010203410102", 4, null)]
        [InlineData("100F0002000A0000FE020102", 254, "0102")]
        [InlineData("100F0002000A0000FE020102", 10, "")]
        [InlineData("1000000100031020", 3, null)]
        [InlineData("ABCD000151123400", 5, null)]
        public void LocatesHeaderElementsAcrossPaddingAndStopsAtInvalidBoundaries(string extensions, byte id, string? expected)
        {
            byte[] wire = Convert.FromHexString("906000010000000000000002" + extensions + "FF");
            Assert.True(RtpPacket.TryParse(wire, out RtpPacket packet));
            Assert.Equal(expected is not null, packet.TryGetHeaderExtension(id, out ReadOnlyMemory<byte> data));
            if (expected is not null)
            {
                Assert.Equal(expected, Convert.ToHexString(data.Span));
            }
            Assert.False(packet.TryGetHeaderExtension(0, out _));
            Assert.False(RtpTransportSequence.TryRead(packet, 1, out _));
        }

        [Fact]
        public void UsesOneCounterAcrossAudioFragmentedVideoAndInPlaceRetransmission()
        {
            RtpTransportSequenceWriter transport = new(3, 65534);
            RtpPacketWriter video = new(96, 20, 0) { Transport = transport, NextFeedbackRequest = new(300, true) };
            RtpPacketWriter audio = new(98, 30, 400) { Transport = transport };
            RtpPacketWriter rtx = new(97, 21, 700) { Transport = transport };
            RtpH264Packetizer sender = new(new byte[] { 0, 0, 1, 0x65, 1, 2, 3, 4, 5, 6, 7, 8 });
            byte[] wire = new byte[40];
            Assert.Throws<ArgumentOutOfRangeException>(() => video.TryWriteVideo(ref sender, 101, wire.AsSpan(0, 23), out _));
            Assert.Equal(24, video.HeaderBytes);
            Assert.Null(video.LastTransportSequence);
            Assert.True(video.TryWriteVideo(ref sender, 101, wire.AsSpan(0, 29), out int length));
            Assert.Equal(29, length);
            Assert.Equal("BEDE000233FFFE812C000000", Convert.ToHexString(wire.AsSpan(12, 12)));
            Assert.Equal(20, video.HeaderBytes);
            Assert.True(RtpPacket.TryParse(wire.AsMemory(0, length), out RtpPacket packet));
            Assert.True(RtpTransportSequence.TryRead(packet, 3, out RtpTransportSequence sequence));
            Assert.Equal(new RtpTransportSequence(65534, new(300, true)), sequence);
            Assert.Equal(300, sequence.Request?.SequenceCount);
            Assert.True(sequence.Request?.IncludeTimestamps);
            Assert.Equal(21, audio.WritePacket([1], 90, false, new byte[21]));
            Assert.Equal((ushort)65535, audio.LastTransportSequence);

            int size = rtx.WriteRetransmission(wire.AsSpan(0, length), wire);
            Assert.Equal(31, size);
            Assert.True(RtpPacket.TryParse(wire.AsMemory(0, size), out RtpPacket repair));
            Assert.Equal(700, repair.Sequence);
            Assert.True(RtpTransportSequence.TryRead(repair, 3, out RtpTransportSequence repeat));
            Assert.Equal(new RtpTransportSequence(0, new(0, false)), repeat);
            Assert.True(new RtpRetransmissionFormat(97, 96).TryRestore(repair, 20, out RtpPacket restored));
            Assert.Equal(0, restored.Sequence);
            Assert.Equal(101u, restored.Timestamp);
            Assert.Equal("7C85010203", Convert.ToHexString(restored.Payload.Span));
            Assert.True(video.TryWriteVideo(ref sender, 101, wire, out _));
            Assert.Equal((ushort)1, video.LastTransportSequence);
            Assert.False(video.TryWriteVideo(ref sender, 101, wire, out _));
            Assert.Equal((ushort)1, video.LastTransportSequence);
        }

        [Fact]
        public void RejectsInvalidMappingsAndKeepsSequenceOnFailure()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new RtpTransportFeedbackRequest(32768, true));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RtpTransportSequenceWriter(0, 0));
            Assert.False(RtpTransportSequence.TryRead(new byte[3], out _));
            RtpPacketWriter media = new(96, 42, 0);
            byte[] wire = new byte[32];
            int bytes = media.WritePacket([9], 0, false, wire);
            RtpPacketWriter rtx = new(97, 43, 2) { Transport = new(3, 11) };
            Assert.Throws<ArgumentException>(() => rtx.WriteRetransmission(wire.AsSpan(0, bytes), wire));
            Assert.Equal(2, rtx.NextSequence);
            Assert.Null(rtx.LastTransportSequence);
            media.NextFeedbackRequest = new(4, true);
            Assert.Throws<InvalidOperationException>(() => media.WritePacket([9], 0, false, wire));
            Assert.Equal(1, media.NextSequence);
        }
    }
}
