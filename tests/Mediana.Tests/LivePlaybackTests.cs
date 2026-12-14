// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.Pcm;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Streaming.Http;

namespace Mediana.Tests
{
    public class LivePlaybackTests
    {
        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(15);

        [Fact]
        public async Task SlowConsumerGetsLastPictureAndBoundedPcmInOrderFromOneSequentialCursor()
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource source = new(Enumerable.Range(0, 200).Select(i => (byte)i).ToArray());
            InterleavedContainer reader = new(source, allocator);
            LivePlaybackOptions options = new()
            {
                EnableAudio = true,
                VideoStreamIndex = 3,
                AudioStreamIndex = 7,
                AudioBufferDuration = TimeSpan.FromTicks(3 * TimeSpan.TicksPerSecond / 8000)
            };
            await using LivePlaybackSession live = FixtureEngine().OpenLivePlayback(reader, allocator, options);
            await live.Completion.WaitAsync(timeout);
            Assert.Equal(201, reader.Reads);
            Assert.Equal(3, live.VideoStream!.StreamIndex);
            Assert.Equal(7, live.AudioStream!.StreamIndex);
            Assert.Equal(new LivePlaybackStatistics(100, 0, 0, 100, 99, 0, 100, 100, 97, 0), live.Statistics);
            using VideoFrame frame = Assert.IsType<VideoFrame>(live.TakeLatest());
            Assert.Null(live.TakeLatest());
            Assert.Null(await live.ReadLatestAsync());
            foreach (byte sample in new byte[] { 195, 197, 199 })
            {
                using AudioFrame block = Assert.IsType<AudioFrame>(await live.ReadAudioAsync());
                Assert.Equal(sample, block.GetPlane(0).Span[0]);
                Assert.Equal(sample / 2, block.Timestamp!.Value.Value);
            }
            Assert.Null(live.TakeAudio());
            Assert.Null(await live.ReadAudioAsync());
            Assert.Equal(1, live.Statistics.TakenFrames);
            Assert.Equal(3, live.Statistics.TakenAudioBlocks);
            await live.DisposeAsync();
            Assert.True(reader.IsDisposed);
            Assert.False(source.IsDisposed);
            Assert.Equal(198, frame.Data.Span[0]);
            Assert.Equal(99, frame.Timestamp!.Value.Value);
            frame.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AvcBFramesAndAacDrainAcrossVerifiedRestart(bool lag)
        {
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory())
                .AddVideoDecoder(new H264DecoderFactory()).AddAudioDecoder(new AacDecoderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Mp4TestData.PathFor("avc-aac.mp4")));
            MediaBufferAllocator allocator = new(long.MaxValue);
            await using ContainerSession container = await engine.OpenContainerAsync(source, allocator, new());
            LivePlaybackOptions options = new()
            {
                EnableAudio = true,
                AudioBufferDuration = TimeSpan.FromSeconds(3),
                MaxVideoLag = lag ? TimeSpan.FromTicks(1) : null,
                TimeProvider = new InitialLagClock()
            };
            await using LivePlaybackSession live = engine.OpenLivePlayback(container, options);
            await Assert.ThrowsAsync<ObjectDisposedException>(async () => await container.ReadPacketAsync());
            await live.Completion.WaitAsync(timeout);
            LivePlaybackStatistics stats = live.Statistics;
            Assert.Equal(8, stats.VideoPackets);
            if (lag)
            {
                Assert.True(stats.VideoRestarts >= 1);
                Assert.Equal(4, stats.SkippedVideoPackets);
                Assert.Equal(3, stats.DecodedFrames);
            }
            else
            {
                Assert.Equal(0, stats.VideoRestarts);
                Assert.Equal(0, stats.SkippedVideoPackets);
                Assert.Equal(8, stats.DecodedFrames);
            }
            Assert.Equal(stats.DecodedFrames - 1, stats.DroppedFrames);
            using VideoFrame frame = Assert.IsType<VideoFrame>(await live.ReadLatestAsync());
            byte[] expected = await Mp4TestData.ReadAsync("avc-aac.sequence.yuv");
            int position = expected.Length * 7 / 8;
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int y = 0; y < frame.Planes[plane].Height; y++)
                {
                    int width = frame.Planes[plane].RowBytes;
                    Assert.True(frame.GetRow(plane, y).SequenceEqual(expected.AsSpan(position, width)));
                    position += width;
                }
            }
            Assert.Equal(expected.Length, position);
            Assert.Equal(0, stats.DroppedAudioBlocks);
            Assert.True(stats.DecodedAudioBlocks > 0);
            await using AudioSession reference = await engine.OpenAudioAsync(source);
            while (await reference.ReadFrameAsync() is AudioFrame block)
            {
                using (block)
                using (AudioFrame actual = Assert.IsType<AudioFrame>(live.TakeAudio()))
                {
                    Assert.Equal(block.Timestamp, actual.Timestamp);
                    Assert.Equal(block.SamplesPerChannel, actual.SamplesPerChannel);
                    for (int plane = 0; plane < block.Format.PlaneCount; plane++)
                    {
                        Assert.True(block.GetPlane(plane).Span.SequenceEqual(actual.GetPlane(plane).Span));
                    }
                }
            }
            Assert.Null(live.TakeAudio());
            Assert.Equal(stats.DecodedAudioBlocks, live.Statistics.TakenAudioBlocks);
            await live.DisposeAsync();
            frame.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task IndependentJpegBurstRetainsOnlyTheLastPictureAndBalancesPacketAndFrameCounts()
        {
            const int count = 256;
            MediaBufferAllocator allocator = new(65536);
            await using MemoryStream stream = new();
            for (int index = 0; index < count; index++)
            {
                stream.Write("--live\r\nContent-Type: image/jpeg\r\n\r\n"u8);
                stream.Write(JpegTestData.Image());
                stream.Write("\r\n"u8);
            }
            stream.Write("--live--\r\n"u8);
            stream.Position = 0;
            MjpegHttpReader camera = MjpegHttpReader.Open(stream, "multipart/x-mixed-replace; boundary=live",
                allocator, new() { FrameRate = new(25, 1) });
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new MjpegDecoderFactory()).Build();
            await using LivePlaybackSession live = engine.OpenLivePlayback(camera, allocator);
            await live.Completion.WaitAsync(timeout);
            using VideoFrame last = Assert.IsType<VideoFrame>(live.TakeLatest());
            Assert.Equal(new MediaTimestamp(count - 1, new(1, 25)), last.Timestamp);
            LivePlaybackStatistics stats = live.Statistics;
            Assert.Equal(count, stats.VideoPackets);
            Assert.Equal(count, stats.DecodedFrames + stats.SkippedVideoPackets);
            Assert.Equal(stats.DecodedFrames, stats.DroppedFrames + stats.TakenFrames);
            Assert.Null(await live.ReadAudioAsync());
            await live.DisposeAsync();
            last.Dispose();
            Assert.True(stream.CanRead);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static MediaEngine FixtureEngine() => new MediaEngineBuilder()
            .AddAudioDecoder(new PcmDecoderFactory()).AddVideoDecoder(new FixtureDecoderFactory()).Build();
    }
}
