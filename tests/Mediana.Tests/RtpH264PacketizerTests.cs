// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpH264PacketizerTests
    {
        [Theory]
        [InlineData("avc-weighted.mp4", 12)]
        [InlineData("avc-444-10-cabac-b.mp4", 18)]
        public async Task Mp4SamplesRoundTripThroughRtpWithoutAnnexBConversion(string file, int expected)
        {
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync(file));
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator))
            {
                int lengthSize = H264Nal.ReadAvcLengthSize(reader.Streams[0].Configuration.Span);
                Assert.Equal(4, lengthSize);
                RtpPacketWriter writer = new(96, 327, 65530);
                using RtpTrackReceiver receiver = new(96, new RtpH264DepacketizerFactory().Create(
                    new(96, MediaKind.Video, "H264", 90000, 1, "packetization-mode=1"), 0, allocator)!);
                byte[] datagram = new byte[200];
                Assert.Equal(expected, reader.Tracks[0].SampleCount);
                for (int index = 0; index < expected; index++)
                {
                    using MediaPacket input = await reader.ReadPacketAtAsync(0, index);
                    RtpH264Packetizer sender = new(input.Data, lengthSize);
                    uint timestamp = (uint)index * 3000;
                    while (writer.TryWriteVideo(ref sender, timestamp, datagram, out int size))
                    {
                        Assert.True(RtpPacket.TryParse(datagram.AsMemory(0, size), out RtpPacket packet));
                        Assert.True(receiver.Push(packet));
                    }
                    using MediaPacket output = Assert.IsType<MediaPacket>(receiver.Read());
                    Assert.Equal(input.Data.Length, output.Data.Length);
                    for (int position = 0; position < input.Data.Length;)
                    {
                        int length = BinaryPrimitives.ReadInt32BigEndian(input.Data.Span[position..]);
                        Assert.Equal(1, BinaryPrimitives.ReadInt32BigEndian(output.Data.Span[position..]));
                        position += lengthSize;
                        Assert.True(input.Data.Span.Slice(position, length).SequenceEqual(output.Data.Span.Slice(position, length)));
                        position += length;
                    }
                    Assert.Null(receiver.Read());
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task RestoresFragmentedMp4PictureAcrossWrapFromOneFeedbackPacket()
        {
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("avc-aac.mp4"));
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator))
            {
                using MediaPacket first = await reader.ReadPacketAtAsync(0, 0);
                RtpH264Packetizer sender = new(first.Data, H264Nal.ReadAvcLengthSize(reader.Streams[0].Configuration.Span));
                RtpPacketWriter writer = new(96, 327, 65534);
                using RtpTrackReceiver receiver = new(96, new RtpH264DepacketizerFactory().Create(
                    new(96, MediaKind.Video, "H264", 90000, 1, "packetization-mode=1"), 0, allocator)!);
                receiver.SetOrigin(90000, 65534);
                ProgressTestContext clock = new();
                TimeSpan window = TimeSpan.FromMilliseconds(50);
                using RtpReorderBuffer reorder = new(receiver, window, allocator, clock);
                using RtpRetransmissionBuffer history = new(327, 32, 150, window, TimeSpan.Zero, allocator);
                byte[] wire = new byte[150];
                while (writer.TryWriteVideo(ref sender, 108000, wire, out int size))
                {
                    Assert.True(history.Store(wire.AsSpan(0, size), TimeSpan.Zero));
                    Assert.True(RtpPacket.TryParse(wire.AsMemory(0, size), out RtpPacket packet));
                    if (packet.Sequence is not (65535 or 0 or 5))
                    {
                        reorder.Push(packet);
                    }
                }
                Assert.Null(receiver.Read());
                TimeSpan age = window / 4;
                clock.Advance(age);
                Span<RtcpNack> entries = stackalloc RtcpNack[4];
                Assert.Equal(1, reorder.GetPendingNacks(entries, age));
                int length = RtcpFeedback.WriteNack(93, 327, entries[..1], wire);
                Assert.True(RtcpPacket.TryRead(wire.AsSpan(0, length), out RtcpPacket control));
                Assert.True(control.TryGetFeedback(out RtcpFeedback feedback));
                Assert.Equal(history.SynchronizationSource, feedback.MediaSource);

                RtpPacketWriter rtx = new(97, 328, 3);
                RtpRetransmissionFormat mapping = new(97, 96);
                byte[] response = new byte[152];
                foreach (ushort sequence in feedback.LostSequences)
                {
                    Assert.True(reorder.IsMissing(sequence));
                    Assert.Equal(RtpResendResult.Success, history.Write(sequence, age, response, out int count, rtx));
                    Assert.True(RtpPacket.TryParse(response.AsMemory(0, count), out RtpPacket repair));
                    Assert.True(mapping.TryRestore(repair, feedback.MediaSource, out RtpPacket restored));
                    reorder.Push(restored);
                }
                Assert.Equal(6, rtx.NextSequence);
                while (reorder.TimeUntilReady() == TimeSpan.Zero)
                {
                    Assert.True(reorder.TryRelease());
                }
                using MediaPacket output = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.Equal(18000, output.PresentationTime?.Value);
                byte[] expected = first.Data.ToArray();
                for (int start = 0; start < expected.Length;)
                {
                    int bytes = BinaryPrimitives.ReadInt32BigEndian(expected.AsSpan(start));
                    BinaryPrimitives.WriteInt32BigEndian(expected.AsSpan(start), 1);
                    start += sizeof(int) + bytes;
                }
                Assert.True(output.Data.Span.SequenceEqual(expected));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void AggregationUsesHighestPriorityAndPreservesTheNextHeader()
        {
            byte[] annexB = [0, 0, 0, 1, 6, 1, 0, 0, 1, 0x67, 2, 0, 0, 1, 0x28, 3, 0, 0, 0, 1, 0x65, 0x80, 4];
            RtpH264Packetizer sender = new(annexB);
            byte[] payload = new byte[16];
            Assert.True(sender.TryWritePayload(payload, out int length, out bool marker));
            Assert.False(marker);
            Assert.Equal("78000206010002670200022803", Convert.ToHexString(payload, 0, length));
            Assert.True(sender.TryWritePayload(payload, out length, out marker));
            Assert.True(marker);
            Assert.Equal("658004", Convert.ToHexString(payload, 0, length));
            Assert.False(sender.TryWritePayload(payload, out length, out marker));
            Assert.False(marker);
            Assert.Equal(0, length);
        }

        [Fact]
        public void FragmentationKeepsPriorityAndDoesNotMarkTheEndOfAnIntermediateSlice()
        {
            byte[] frame = [0, 8, 0x41, 0x81, 2, 3, 4, 5, 6, 7, 0, 2, 0x21, 8];
            RtpH264Packetizer sender = new(frame, 2);
            Assert.Throws<ArgumentException>(() => sender.TryWritePayload(new byte[2], out _, out _));
            Span<byte> payload = stackalloc byte[16];
            Assert.True(sender.TryWritePayload(payload[..5], out int length, out bool marker));
            Assert.False(marker);
            Assert.Equal("5C81810203", Convert.ToHexString(payload[..length]));
            Assert.True(sender.TryWritePayload(payload[..3], out length, out marker));
            Assert.False(marker);
            Assert.Equal("5C0104", Convert.ToHexString(payload[..length]));
            Assert.True(sender.TryWritePayload(payload, out length, out marker));
            Assert.False(marker);
            Assert.Equal("5C41050607", Convert.ToHexString(payload[..length]));
            Assert.True(sender.TryWritePayload(payload, out length, out marker));
            Assert.True(marker);
            Assert.Equal("2108", Convert.ToHexString(payload[..length]));
        }

        [Fact]
        public void SingleNalModeNeverAggregatesOrFragmentsAndCanRetryWithMoreSpace()
        {
            byte[] accessUnit = [2, 0x67, 1, 4, 0x65, 0x80, 2, 3];
            RtpH264Packetizer sender = new(accessUnit, 1, RtpH264PacketizationMode.SingleNalUnit);
            byte[] output = new byte[12];
            Assert.True(sender.TryWritePayload(output, out int length, out bool marker));
            Assert.False(marker);
            Assert.Equal(2, length);
            Assert.Throws<ArgumentException>(() => sender.TryWritePayload(new byte[3], out _, out _));
            Assert.True(sender.TryWritePayload(output, out length, out marker));
            Assert.True(marker);
            Assert.Equal("65800203", Convert.ToHexString(output, 0, length));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(4)]
        public void RestoresNalPayloadsAcrossAllSizesAndFramings(int lengthSize)
        {
            byte[][] units = [[0x67, 0x64, 5], [0x68, 1], [0x65, 0x80, 0, 0, 3, 1, 2, 3, 4], [0x65, 0x40, 7]];
            byte[] expected = Frame(units, 0);
            byte[] input = Frame(units, lengthSize);
            MediaBufferAllocator allocator = new(4096);
            for (int size = 3; size <= expected.Length; size++)
            {
                using RtpTrackReceiver receiver = new(96, new RtpH264DepacketizerFactory().Create(
                    new(96, MediaKind.Video, "H264", 90000, 1, "packetization-mode=1"), 0, allocator)!);
                RtpH264Packetizer sender = new(input, lengthSize);
                RtpPacketWriter writer = new(96, 42, 65535);
                byte[] datagram = new byte[RtpPacket.FixedHeaderBytes + size];
                int delivered = 0;
                while (writer.TryWriteVideo(ref sender, 3200, datagram, out int bytes))
                {
                    Assert.Equal(0, delivered);
                    Assert.True(RtpPacket.TryParse(datagram.AsMemory(0, bytes), out RtpPacket packet));
                    Assert.True(receiver.Push(packet));
                    using MediaPacket? result = receiver.Read();
                    Assert.Equal(packet.Marker, result is not null);
                    if (result is not null)
                    {
                        Assert.True(result.IsKeyFrame);
                        Assert.True(result.Data.Span.SequenceEqual(expected));
                        delivered++;
                    }
                }
                Assert.Equal(1, delivered);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void UnitsBeyondTheAggregationLengthFieldAreNeverTruncated()
        {
            byte[] large = new byte[ushort.MaxValue + 1];
            large[0] = 0x65;
            large[^1] = 1;
            byte[] accessUnit = Frame([[0x67, 5], large, [0x68, 6]], 4);
            RtpH264Packetizer sender = new(accessUnit, 4);
            byte[] payload = new byte[large.Length + 32];
            Assert.True(sender.TryWritePayload(payload, out int size, out bool marker));
            Assert.False(marker);
            Assert.Equal(2, size);
            Assert.True(sender.TryWritePayload(payload, out size, out marker));
            Assert.False(marker);
            Assert.True(payload.AsSpan(0, size).SequenceEqual(large));
            Assert.True(sender.TryWritePayload(payload, out size, out marker));
            Assert.True(marker);
            Assert.Equal(2, size);
        }

        [Theory]
        [InlineData("0265", 1)]
        [InlineData("000000", 4)]
        [InlineData("00000198", 0)]
        [InlineData("00000118", 0)]
        [InlineData("0000017C0501", 0)]
        [InlineData("026701021801", 1)]
        [InlineData("0100", 1)]
        public void RejectsMalformedOrNestedNalUnits(string hex, int lengthSize)
        {
            RtpH264Packetizer sender = new(Convert.FromHexString(hex), lengthSize);
            Assert.Throws<InvalidDataException>(() => sender.TryWritePayload(new byte[64], out _, out _));
            Assert.Throws<InvalidDataException>(() => sender.TryWritePayload(new byte[64], out _, out _));
        }

        private static byte[] Frame(byte[][] units, int width)
        {
            using MemoryStream frame = new();
            Span<byte> field = stackalloc byte[4];
            foreach (byte[] unit in units)
            {
                BinaryPrimitives.WriteInt32BigEndian(field, width == 0 ? 1 : unit.Length);
                frame.Write(width == 0 ? field : field[^width..]);
                frame.Write(unit);
            }
            return frame.ToArray();
        }
    }
}
