// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana.Tests
{
    public class H264IndexedOpeningTests
    {
        [Theory]
        [InlineData("Mp4", "hls-on-demand.mp4", 0)]
        [InlineData("Mp4", "avc-mbaff-x264-420-tff.mp4", 0)]
        [InlineData("Matroska", "avc-aac-attachment.mkv", 21)]
        public async Task ReturnsCompleteOpeningIdrWithinOnePacket(string directory, string name, int milliseconds)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", directory, name);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using VideoSession session = await CreateEngine().OpenVideoAsync(source, new MediaOpenOptions { MaxPacketReads = 1 });
            using VideoFrame? frame = await session.ReadFrameAsync();
            Assert.NotNull(frame);
            Assert.Equal(new MediaTimestamp(milliseconds, new(1, 1000)), frame.Timestamp);
        }

        [Fact]
        public async Task ContinuingAfterEarlyOutputPreservesBFramesAndDrainsEveryGroup()
        {
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Mp4TestData.PathFor("hls-on-demand.mp4")));
            await using VideoSession session = await CreateEngine().OpenVideoAsync(source);
            for (int picture = 0; picture < 60; picture++)
            {
                using VideoFrame? frame = await session.ReadFrameAsync();
                Assert.NotNull(frame);
                Assert.Equal(new MediaTimestamp(picture, new(1, 5)), frame.Timestamp);
            }
            Assert.Null(await session.ReadFrameAsync());
        }

        [Fact]
        public async Task RechecksTheWindowAfterForwardAndReverseSeek()
        {
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Mp4TestData.PathFor("hls-on-demand.mp4")));
            await using VideoSession session = await CreateEngine().OpenVideoAsync(source, new MediaOpenOptions { MaxPacketReads = 3 });
            using VideoFrame? first = await session.ReadFrameAsync();
            Assert.NotNull(first);
            MediaTimestamp later = new(4, new(1, 1));
            await session.SeekAsync(later);
            using VideoFrame? middle = await session.ReadFrameAsync();
            Assert.NotNull(middle);
            Assert.Equal(later, middle.Timestamp);
            await session.SeekAsync(new(0, new(1, 1)));
            using VideoFrame? repeated = await session.ReadFrameAsync();
            Assert.NotNull(repeated);
            Assert.Equal(first.Timestamp, repeated.Timestamp);
            Assert.Equal(first.Duration, repeated.Duration);
            Assert.True(first.Data.Span.SequenceEqual(repeated.Data.Span));
        }

        [Theory]
        [InlineData("hls-on-demand.mp4", "stss", 12, 3)]
        [InlineData("hls-on-demand.mp4", "ctts", 20, 1024)]
        [InlineData("hls-on-demand.mp4", "ctts", 20, 2048)]
        [InlineData("avc-mbaff-x264-420-tff.mp4", "stss", 12, 5)]
        public async Task KeepsReorderingForPotentialResetOrConflictingPresentationTime(
            string name, string box, int offset, int value)
        {
            byte[] bytes = await Mp4TestData.ReadAsync(name);
            Mp4TestData.SetUInt32(bytes, box, offset, (uint)value);
            MediaBufferAllocator allocator = new(long.MaxValue);
            await using (RandomAccessStreamByteSource source = new(new MemoryStream(bytes)))
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator))
            {
                MediaReadBudget budget = new();
                using MediaDecodePipeline<VideoFrame> pipeline = new(reader,
                    new H264DecoderFactory().Create(reader.Streams[0], allocator), 0, sharedReadBudget: budget);
                using VideoFrame? frame = await pipeline.ReadAsync();
                Assert.NotNull(frame);
                Assert.True(budget.PacketReads > 1);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static MediaEngine CreateEngine() => new MediaEngineBuilder()
            .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
            .AddContainer(new MatroskaReaderFactory())
            .AddVideoDecoder(new H264DecoderFactory())
            .Build();
    }
}
