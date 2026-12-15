// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpAv1Tests
    {
        private static RtpPayloadDescription Description => new(96, MediaKind.Video, "aV1", 90000, 1);

        [Fact]
        public void RequiresVideoMappingAndValidProfileLevelAndTier()
        {
            MediaBufferAllocator allocator = new(4096);
            RtpAv1DepacketizerFactory factory = new();
            using IRtpDepacketizer reader = Assert.IsAssignableFrom<IRtpDepacketizer>(factory.Create(
                Description with { FormatParameters = "profile=2; level-idx=8; tier=1; unknown=43" }, 2, allocator));
            Assert.Equal(StreamFormats.Av1InBand, reader.Stream.Format);
            Assert.Equal("av1", reader.Stream.CodecId);
            Assert.Equal(2, reader.Stream.StreamIndex);
            Assert.Null(factory.Create(Description with { ClockRate = 48000 }, 0, allocator));
            Assert.Null(factory.Create(Description with { Kind = MediaKind.Audio }, 0, allocator));
            Assert.Null(factory.Create(Description with { Encoding = "VP9" }, 0, allocator));
            Assert.Null(factory.Create(Description with { FormatParameters = "profile=3" }, 0, allocator));
            Assert.Null(factory.Create(Description with { FormatParameters = "level-idx=32" }, 0, allocator));
            Assert.Null(factory.Create(Description with { FormatParameters = "tier=2" }, 0, allocator));
        }

        [Theory]
        [InlineData("12000A0100320110", "280208003010")]
        [InlineData("0A01002A0103320110", "380208000228033010")]
        [InlineData("0A01002A01032A0104320110", "08020800022803022804023010")]
        [InlineData("0A0100320130", "200208003030")]
        [InlineData("12000A0100420111320110", "280208003010")]
        [InlineData("0A01003010", "280208003010")]
        [InlineData("0A0118320100", "280208183000")]
        public void CompactLengthsAndSequenceFlagsMatchTheCodedPictures(string input, string expected)
        {
            RtpAv1Packetizer sender = new(Convert.FromHexString(input));
            Span<byte> payload = stackalloc byte[64];
            Assert.True(sender.TryWritePayload(payload, out int size, out bool marker));
            Assert.True(marker);
            Assert.Equal(expected, Convert.ToHexString(payload[..size]));
            Assert.False(sender.TryWritePayload(payload, out size, out marker));
            Assert.Equal(0, size);
            Assert.False(marker);
        }

        [Fact]
        public void DistinctSpatialAndTemporalLayersNeverShareAnAggregation()
        {
            RtpAv1Packetizer sender = new([0x0a, 1, 0, 0x36, 0, 1, 0x10, 0x36, 8, 1, 2, 0x36, 0x20, 1, 3]);
            Span<byte> payload = stackalloc byte[64];
            Assert.True(sender.TryWritePayload(payload, out int size, out bool marker));
            Assert.False(marker);
            Assert.Equal("28020800340010", Convert.ToHexString(payload[..size]));
            Assert.True(sender.TryWritePayload(payload, out size, out marker));
            Assert.False(marker);
            Assert.Equal("10340802", Convert.ToHexString(payload[..size]));
            Assert.True(sender.TryWritePayload(payload, out size, out marker));
            Assert.True(marker);
            Assert.Equal("10342003", Convert.ToHexString(payload[..size]));
        }

        [Fact]
        public void HandlesAllFragmentAndLengthBoundariesAndReleasesStorage()
        {
            MediaBufferAllocator allocator = new(65536);
            byte[] unit = [0x0a, 1, 0, 0x2a, 1, 3, 0x2a, 1, 4, 0x36, 8, 0x81, 1, 0x10, .. new byte[128], 0x2a, 1, 2];
            for (int capacity = 3; capacity < unit.Length + 4; capacity++)
            {
                using RtpTrackReceiver receiver = Create(allocator);
                RtpAv1Packetizer sender = new(unit);
                byte[] payload = new byte[capacity];
                ushort sequence = 65532;
                bool marked = false;
                while (sender.TryWritePayload(payload, out int size, out bool marker))
                {
                    Assert.False(marked);
                    marked = marker;
                    Assert.True(receiver.Push(new(96, marker, sequence, uint.MaxValue, 7, payload.AsMemory(0, size))));
                    sequence = unchecked((ushort)(sequence + 1));
                }
                Assert.True(marked);
                using MediaPacket packet = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.True(packet.IsKeyFrame);
                Assert.Equal(unit, packet.Data.ToArray());
                Assert.Null(receiver.Read());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void SplitExplicitSizesAndExtensionHeadersSurviveBufferGrowth()
        {
            MediaBufferAllocator allocator = new(16384);
            using (RtpTrackReceiver receiver = Create(allocator))
            {
                Push(receiver, 0, 5, false, [0x68, 2, 8, 0, 0x36]);
                Push(receiver, 1, 5, false, [0xd0, 0, 0x81]);
                Push(receiver, 2, 5, true, [0x90, 8, 0x10, .. new byte[1024]]);
                using MediaPacket packet = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.Equal(new byte[] { 10, 1, 0, 0x36, 0, 0x81, 8, 0x10 }, packet.Data.Span[..8].ToArray());
                Assert.Equal(1032, packet.Data.Length);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void FragmentedTileListsAndTemporalDelimitersDoNotConsumeThePictureBudget()
        {
            MediaBufferAllocator allocator = new(1024);
            using (RtpTrackReceiver receiver = Create(allocator))
            {
                Push(receiver, 1, 42, false, [0x38, 1, 0x10, 2, 8, 0, 0x40]);
                Push(receiver, 2, 42, false, [0x50, 0x40, .. new byte[2048]]);
                Push(receiver, 3, 42, true, [0xa0, 1, 0, 0x30, 0x10]);
                using MediaPacket output = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.Equal("0A0100320110", Convert.ToHexString(output.Data.Span));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void ExtensionSplitAcrossPacketsMustMatchTheLayerOfTheFirstFragment()
        {
            MediaBufferAllocator allocator = new(4096);
            using (RtpTrackReceiver receiver = Create(allocator))
            {
                Push(receiver, 0, 1, false, [0x60, 3, 0x2c, 0, 1, 0x34]);
                Assert.Throws<InvalidDataException>(() => Push(receiver, 1, 1, true, [0x90, 8, 0x10]));
                Assert.Null(receiver.Read());
                Push(receiver, 2, 2, true, [0x28, 2, 8, 0, 0x30, 0x10]);
                using MediaPacket output = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.True(output.IsKeyFrame);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void FourOrMoreElementsKeepExplicitLengthsAcrossLeb128Boundaries()
        {
            byte[] unit = [10, 1, 0, 42, 1, 3, 42, 1, 4, 50, 0x80, 0x80, 1, 0x10, .. new byte[16383]];
            foreach (int limit in new[] { 138, 139, 140, 141, 142, 16396, 16397, 16398, 16399 })
            {
                using RtpTrackReceiver receiver = Create(new(128 * 1024));
                RtpAv1Packetizer sender = new(unit);
                byte[] payload = new byte[limit];
                ushort sequence = 0;
                while (sender.TryWritePayload(payload, out int written, out bool marker))
                {
                    if (sequence == 0)
                    {
                        Assert.Equal(0, payload[0] & 0x30);
                    }
                    Assert.True(receiver.Push(new(96, marker, sequence++, 0, 7, payload.AsMemory(0, written))));
                }
                using MediaPacket output = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.Equal(unit, output.Data.ToArray());
            }
        }

        [Fact]
        public void TimestampChangesAndEndOfInputDrainUnmarkedPicturesInOrder()
        {
            using RtpTrackReceiver receiver = Create(new(8192));
            Push(receiver, 1, uint.MaxValue, false, [0x28, 2, 8, 0, 0x30, 0x10]);
            Assert.Null(receiver.Read());
            Push(receiver, 2, 89, true, [0x10, 0x30, 0x30]);
            using MediaPacket first = Assert.IsType<MediaPacket>(receiver.Read());
            using MediaPacket second = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.True(first.IsKeyFrame);
            Assert.False(second.IsKeyFrame);
            Assert.Equal(0, first.PresentationTime!.Value.Value);
            Assert.Equal(90, second.PresentationTime!.Value.Value);
            Push(receiver, 3, 179, false, [0x10, 0x30, 0x30]);
            receiver.CompleteInput();
            using MediaPacket final = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.Equal(180, final.PresentationTime!.Value.Value);
            Assert.Null(receiver.Read());
        }

        [Fact]
        public void AFailedFragmentRentalDoesNotPublishThePrefixOrConsumeTheNextSequence()
        {
            MediaBufferAllocator allocator = new(1024);
            using (RtpTrackReceiver receiver = Create(allocator))
            {
                Push(receiver, 0, 0, false, [0x68, 2, 8, 0, 0x30, 0x10]);
                Assert.Throws<MediaMemoryLimitException>(() => Push(receiver, 1, 0, true, [0x90, .. new byte[2048]]));
                Assert.Null(receiver.Read());
                Push(receiver, 2, 1, true, [0x28, 2, 8, 0, 0x30, 0x10]);
                using MediaPacket output = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.Equal("0A0100320110", Convert.ToHexString(output.Data.Span));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void LossRequiresACompleteNewSequenceAndDoesNotPublishPartialFrames()
        {
            using RtpTrackReceiver receiver = Create(new(8192));
            Push(receiver, 3, 1, true, [0x28, 2, 8, 0, 0x30, 0x10]);
            using MediaPacket first = Assert.IsType<MediaPacket>(receiver.Read());
            Push(receiver, 4, 2, false, [0x50, 0x30, 0x30]);
            Push(receiver, 6, 2, true, [0x90, 4, 5]);
            Push(receiver, 7, 3, true, [0x10, 0x30, 0x30]);
            Assert.Null(receiver.Read());
            Push(receiver, 8, 4, true, [0x28, 2, 8, 0, 0x30, 0x10]);
            using MediaPacket recovered = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.True(recovered.IsKeyFrame);
            Push(receiver, 9, 5, false, [0x50, 0x30, 0x30]);
            receiver.CompleteInput();
            Assert.Null(receiver.Read());
        }

        [Theory]
        [InlineData("10")]
        [InlineData("9801")]
        [InlineData("500810")]
        [InlineData("2080")]
        [InlineData("20020800")]
        [InlineData("0000")]
        [InlineData("00808080808080808000")]
        [InlineData("10320210")]
        [InlineData("2003340010340810")]
        public void InvalidPayloadsDoNotEscapeOrRetainBuffers(string input)
        {
            MediaBufferAllocator allocator = new(4096);
            using (RtpTrackReceiver receiver = Create(allocator))
            {
                Assert.Throws<InvalidDataException>(() => Push(receiver, 0, 0, true, Convert.FromHexString(input)));
                Assert.Null(receiver.Read());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static RtpTrackReceiver Create(MediaBufferAllocator allocator) =>
            new(96, new RtpAv1DepacketizerFactory().Create(Description, 3, allocator)!);

        private static void Push(RtpTrackReceiver receiver, ushort sequence, uint time, bool marker, byte[] data) =>
            Assert.True(receiver.Push(new(96, marker, sequence, time, 7, data)));
    }
}
