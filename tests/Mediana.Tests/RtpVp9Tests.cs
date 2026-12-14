// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpVp9Tests
    {
        [Fact]
        public void FlexibleDescriptorIncludesThreeReferencesTwoResolutionsAndPictureGroup()
        {
            ReadOnlySpan<byte> payload = [
                0xff, 0x92, 0x34, 0x53, 3, 5, 8,
                0x3f, 0, 80, 0, 45, 0, 160, 0, 90,
                2, 0x17, 1, 0x2b, 1, 2, 0x86
            ];
            for (int end = 0; end < payload.Length; end++)
            {
                Assert.False(RtpVp9PayloadDescriptor.TryParse(payload[..end], out _));
            }
            Assert.True(RtpVp9PayloadDescriptor.TryParse(payload, out RtpVp9PayloadDescriptor header));
            Assert.Equal(new RtpVp9PayloadDescriptor(payload.Length - 1, true, true, true, true, 0x1234,
                0x53, null, true, 3, 2), header);
            Assert.Equal(1, header.SpatialLayer);
            Assert.Equal(2, header.TemporalLayer);
            Assert.True(header.SwitchingUpPoint);
            Assert.True(header.DependsOnLowerLayer);
        }

        [Theory]
        [InlineData("1C82")]
        [InlineData("DC010086")]
        [InlineData("DC010303030286")]
        [InlineData("2C010082")]
        [InlineData("2C200082")]
        [InlineData("0E08012082")]
        [InlineData("0E1082")]
        public void RejectsInvalidReferencesLayersAndTruncatedStructures(string bytes) =>
            Assert.False(RtpVp9PayloadDescriptor.TryParse(Convert.FromHexString(bytes), out _));

        [Fact]
        public void ReceivesBaseLayerBeforePictureMarkerAndIgnoresEnhancementData()
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Create(allocator);
            Assert.Equal(StreamFormats.Vp9, receiver.Stream.Format);
            byte[] start = [0xa8, 0x7f, 0, 255, 0x82];
            Push(receiver, 65534, 0xfffffff0, false, start);
            start.AsSpan().Clear();
            Assert.Null(receiver.Read());
            Push(receiver, 65535, 0xfffffff0, false, [0xa4, 0x7f, 0, 255, 2]);
            CheckFrame(receiver, true, 0, [0x82, 2]);
            Push(receiver, 0, 0xfffffff0, true, [0xac, 0x7f, 3, 255, 0x86]);
            Assert.Null(receiver.Read());
            Push(receiver, 1, 0x10, true, [0xec, 0x80, 0, 0x20, 255, 0x86]);
            CheckFrame(receiver, false, 32, [0x86]);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(3, 500, "840101")]
        [InlineData(2, 501, "840101")]
        [InlineData(2, 500, "840201")]
        [InlineData(2, 500, "800101")]
        [InlineData(2, 500, "C40101")]
        public void BrokenFragmentDiscardsPredictionChainUntilCodedKeyFrame(int sequence, int time, string last)
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Create(allocator);
            Push(receiver, 0, 0, true, [0x0c, 0x82]);
            CheckFrame(receiver, true, 0, [0x82]);
            Push(receiver, 1, 500, false, [0x88, 1, 0x86]);
            Push(receiver, (ushort)sequence, (uint)time, true, Convert.FromHexString(last));
            Assert.Null(receiver.Read());
            Push(receiver, (ushort)(sequence + 1), 900, true, [0x0c, 0x86]);
            Assert.Null(receiver.Read());
            Push(receiver, (ushort)(sequence + 2), 950, true, [0x0c, 0x88]);
            Assert.Null(receiver.Read());
            Push(receiver, (ushort)(sequence + 3), 1000, true, [0x0c, 0xb1]);
            CheckFrame(receiver, true, 1000, [0xb1]);
            receiver.CompleteInput();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void CompletedFrameOutlivesReceiverWhileDamagedInputReleasesStorage()
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Create(allocator);
            Push(receiver, 1, 0, false, [0x08, 0x82]);
            Assert.Throws<InvalidDataException>(() => Push(receiver, 2, 0, true, [0x84, 0x80]));
            Push(receiver, 3, 1, true, [0x0c, 0x86]);
            Assert.Null(receiver.Read());
            Push(receiver, 4, 2, false, [0x08, 0x82]);
            Push(receiver, 5, 2, false, []);
            Push(receiver, 6, 2, true, [0x04, 2]);
            Assert.Throws<InvalidOperationException>(() => Push(receiver, 7, 3, true, [0x4c, 0x86]));
            using MediaPacket result = Assert.IsType<MediaPacket>(receiver.Read());
            Push(receiver, 7, 3, false, [0x48, 0x86]);
            receiver.Dispose();
            Assert.Equal(new byte[] { 0x82, 2 }, result.Data.ToArray());
            result.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void SelectsOnlySupportedVideoMappings()
        {
            RtpVp9DepacketizerFactory factory = new();
            MediaBufferAllocator allocator = new(4096);
            RtpPayloadDescription mapping = new(96, MediaKind.Video, "vp9", 90000, 1);
            Assert.Null(factory.Create(mapping with { FormatParameters = "profile-id=4" }, 0, allocator));
            Assert.Null(factory.Create(mapping with { ClockRate = 8000 }, 0, allocator));
            Assert.Null(factory.Create(mapping with { Kind = MediaKind.Audio }, 0, allocator));
            Assert.Null(factory.Create(mapping with { Encoding = "VP8" }, 0, allocator));
        }

        private static RtpTrackReceiver Create(MediaBufferAllocator allocator) =>
            new(96, new RtpVp9DepacketizerFactory().Create(new(96, MediaKind.Video, "vP9", 90000, 1), 4, allocator)!);

        private static void Push(RtpTrackReceiver receiver, ushort sequence, uint time, bool marker, byte[] payload) =>
            Assert.True(receiver.Push(new(96, marker, sequence, time, 42, payload)));

        private static void CheckFrame(RtpTrackReceiver receiver, bool key, long timestamp, ReadOnlySpan<byte> data)
        {
            using MediaPacket packet = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.Equal(4, packet.StreamIndex);
            Assert.Equal(key, packet.IsKeyFrame);
            Assert.Equal(new MediaTimestamp(timestamp, new TimeBase(1, 90000)), packet.PresentationTime);
            Assert.True(packet.Data.Span.SequenceEqual(data));
        }
    }
}
