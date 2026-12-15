// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Opus;
using Mediana.Codecs.Vorbis;
using Mediana.Codecs.Vp8;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Containers.Ogg;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    public class WebmWriterTests
    {
        private static readonly TimeBase VideoClock = new(1, 30);
        private static readonly TimeBase Milliseconds = new(1, 1000);

        [Theory]
        [InlineData("Vp8", "motion.webm")]
        [InlineData("Vp8", "altref.webm")]
        [InlineData("Vp9", "main8.webm")]
        [InlineData("Vp9", "alpha.webm")]
        [InlineData("Vp9", "altref.webm")]
        [InlineData("Av1", "interOrdered.mkv")]
        public async Task CompressedVideoCopyPreservesPayloadAndPresentationTime(string folder, string filename)
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using RandomAccessStreamByteSource input = Open(folder, filename);
            using MemoryStream output = new();
            await Engine().RemuxAsync(input, output, "webm", allocator);
            Assert.Equal(0, allocator.AllocatedBytes);
            await using RandomAccessStreamByteSource copy = new(new MemoryStream(output.ToArray()));
            await using MatroskaReader original = await MatroskaReader.OpenAsync(input, allocator);
            await using MatroskaReader result = await MatroskaReader.OpenAsync(copy, allocator);
            EncodedStreamInfo stream = Assert.Single(original.Streams);
            EncodedStreamInfo copied = Assert.Single(result.Streams);
            Assert.Equal(stream.Format, copied.Format);
            Assert.Equal(stream.VideoDimensions, copied.VideoDimensions);
            Assert.Equal(stream.CodecId, copied.CodecId);
            Assert.True(stream.Configuration.Span.SequenceEqual(copied.Configuration.Span));
            long count = original.GetPacketCount(0);
            Assert.Equal(count, result.GetPacketCount(0));
            for (long i = 0; i < count; i++)
            {
                using MediaPacket expected = await original.ReadPacketAtAsync(0, i);
                using MediaPacket actual = await result.ReadPacketAtAsync(0, i);
                Assert.True(expected.Data.Span.SequenceEqual(actual.Data.Span));
                Assert.Equal(expected.PresentationTime, actual.PresentationTime);
                Assert.Equal(expected.IsKeyFrame, actual.IsKeyFrame);
                if (expected.TryGetSideData(EncodedAlphaPlane.Kind, out MediaPacketSideDataView alpha))
                {
                    Assert.True(actual.TryGetSideData(EncodedAlphaPlane.Kind, out MediaPacketSideDataView actualAlpha));
                    Assert.True(alpha.Data.Span.SequenceEqual(actualAlpha.Data.Span));
                }
            }
        }

        [Theory]
        [InlineData("Ogg", "opus-stereo.ogg", 65760)]
        [InlineData("Ogg", "vorbis-stereo.ogg", 60417)]
        [InlineData("Matroska", "opus-mono.webm", 48816)]
        [InlineData("Matroska", "vorbis-mono.webm", 45632)]
        public async Task AudioCopyKeepsPrerollAndEndTrim(string folder, string filename, int samples)
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using RandomAccessStreamByteSource input = Open(folder, filename);
            using MemoryStream output = new();
            MediaEngine engine = Engine();
            await engine.RemuxAsync(input, output, "webm", allocator);
            Assert.Equal(0, allocator.AllocatedBytes);
            await using RandomAccessStreamByteSource copy = new(new MemoryStream(output.ToArray()));
            await VerifyAudioAsync(engine, copy, 0, samples);
        }

        [Theory]
        [InlineData("webm", true)]
        [InlineData("webm", false)]
        [InlineData("matroska", true)]
        [InlineData("matroska", false)]
        public async Task InterleavedCameraRecordingCanBeReopenedAndSought(string container, bool indexed)
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            using MemoryStream file = new();
            using MpegTsTestOutput pipe = new();
            Stream destination = indexed ? file : pipe;
            MediaEngine engine = Engine();
            await RecordAsync(engine, destination, allocator, container);
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.True(destination.CanWrite);
            byte[] bytes = (indexed ? file : pipe.Bytes).ToArray();
            Assert.Equal(indexed, bytes.AsSpan().IndexOf(new byte[] { 0x1C, 0x53, 0xBB, 0x6B }) >= 0);
            await using RandomAccessStreamByteSource source = new(new MemoryStream(bytes));
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                Assert.Equal(container, reader.Info.FormatId);
                Assert.Equal(indexed, reader.Info.DeclaredDuration.HasValue);
                Assert.Equal(12, reader.GetPacketCount(0));
            }
            await using (StreamByteSource forward = new(new MemoryStream(bytes)))
            {
                await VerifyAudioAsync(engine, forward, 1, 65760);
            }
            await VerifyAudioAsync(engine, source, 1, 65760);
            await using VideoSession video = await engine.OpenVideoAsync(source, 0);
            List<byte[]> pictures = [];
            for (int index = 0; index < 12; index++)
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await video.ReadFrameAsync());
                Assert.Equal(Time(index), frame.Timestamp);
                Assert.Equal(new SampleAspectRatio(4, 3), frame.Format.SampleAspectRatio);
                pictures.Add(frame.Data.ToArray());
            }
            Assert.Null(await video.ReadFrameAsync());
            foreach (int index in new[] { 8, 0, 11, 5 })
            {
                await video.SeekAsync(Time(index));
                using VideoFrame frame = Assert.IsType<VideoFrame>(await video.ReadFrameAtOrAfterAsync(Time(index)));
                Assert.Equal(Time(index), frame.Timestamp);
                Assert.True(frame.Data.Span.SequenceEqual(pictures[index]));
            }
        }

        [Fact]
        public async Task CopyKeepsBlockTimeWhenTheDecoderWouldRecoverASubMillisecondCadence()
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using RandomAccessStreamByteSource video = Open("Vp8", "motion.webm");
            await using MatroskaReader reader = await MatroskaReader.OpenAsync(video, allocator);
            using MediaPacket first = await reader.ReadPacketAtAsync(0, 0);
            using MediaPacket second = await reader.ReadPacketAtAsync(0, 1);
            byte[] data = MatroskaVideoTestData.Document("V_VP8", 33_333_333,
                MatroskaIndexTestData.Block(payload: first.Data.ToArray()),
                MatroskaIndexTestData.Block(timestamp: 34, flags: 0, payload: second.Data.ToArray()));
            await using TrackingRandomAccessSource source = new(data);
            using MemoryStream output = new();
            await Engine().RemuxAsync(source, output, "webm", allocator);
            byte[] expectedBlock = [0x81, 0, 34, 0, .. second.Data.Span];
            Assert.True(output.ToArray().AsSpan().IndexOf(expectedBlock) >= 0);
            await using TrackingRandomAccessSource copy = new(output.ToArray());
            await using MatroskaReader recorded = await MatroskaReader.OpenAsync(copy, allocator);
            Assert.Equal(new MediaTimestamp(33_333_333, new(1, 1_000_000_000)), recorded.GetPacketTiming(0, 1).PresentationTime);
        }

        [Fact]
        public async Task PartialWriteReleasesQueuedAudioAndVideo()
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            using MpegTsTestOutput pipe = new() { FailOnWrite = 3 };
            await Assert.ThrowsAsync<IOException>(() => RecordAsync(Engine(), pipe, allocator, "webm"));
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(pipe.WasDisposed);
        }

        private static async Task RecordAsync(MediaEngine engine, Stream destination, MediaBufferAllocator allocator, string container)
        {
            await using RandomAccessStreamByteSource source = Open("Ogg", "opus-stereo.ogg");
            await using OggReader audio = await OggReader.OpenAsync(source, allocator);
            VideoFormat format = new(64, 48, VideoPixelFormat.Yuv420P8, sampleAspectRatio: new(4, 3));
            using Vp8Encoder encoder = new Vp8EncoderFactory(32, 4).Create(format, VideoClock, allocator, 7);
            await using IContainerWriter writer = engine.CreateContainerWriter(container, destination, [encoder.Stream, audio.Streams[0]], allocator);
            int frame = 0;
            while (await audio.ReadPacketAsync() is MediaPacket packet)
            {
                using (packet)
                {
                    while (frame < 12 && packet.PresentationTime is MediaTimestamp pts && pts.CompareTo(new(frame, VideoClock)) >= 0)
                    {
                        using VideoFrame input = Vp8EncoderTests.Picture(format, frame++);
                        Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                        using MediaPacket picture = encoder.Receive().Value;
                        await writer.WritePacketAsync(picture);
                    }
                    await writer.WritePacketAsync(packet);
                }
            }
            await writer.CompleteAsync();
        }

        private static async Task VerifyAudioAsync(MediaEngine engine, IByteSource source, int index, int expectedSamples)
        {
            await using AudioSession session = await engine.OpenAudioAsync(source, index);
            int samples = 0;
            while (await session.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame) { samples += frame.SamplesPerChannel; }
            }
            Assert.Equal(expectedSamples, samples);
        }

        private static MediaTimestamp Time(int index) => new MediaTimestamp(index, VideoClock).Rescale(Milliseconds, TimestampRounding.NearestEven);

        private static RandomAccessStreamByteSource Open(string folder, string name) =>
            new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", folder, name)));

        private static MediaEngine Engine() => new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
            .AddContainer(new OggReaderFactory()).AddContainerWriter(new WebmWriterFactory()).AddContainerWriter(new MatroskaWriterFactory())
            .AddVideoDecoder(new Vp8DecoderFactory())
            .AddAudioDecoder(new OpusDecoderFactory()).AddAudioDecoder(new VorbisDecoderFactory()).Build();
    }
}
