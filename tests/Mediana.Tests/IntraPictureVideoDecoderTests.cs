// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.HuffYuv;
using Mediana.Codecs.Lagarith;
using Mediana.Codecs.Pcm;
using Mediana.Codecs.UtVideo;
using Mediana.Codecs.Vc3;
using Mediana.Containers.Avi;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.IO;

namespace Mediana.Tests
{
    public class IntraPictureVideoDecoderTests
    {
        private static string Root => Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport");

        [Theory]
        [InlineData("vc3-hqx.mov")]
        [InlineData("huffyuv-median.avi")]
        [InlineData("ffvhuff-rgb24.avi")]
        [InlineData("ffvhuff-yuv422p10le-field-median.avi")]
        [InlineData("utvideo-median.avi")]
        [InlineData("lagarith-yv12.avi")]
        public async Task OmittingAPicturePreservesLaterPixelsAndTiming(string file)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory()).AddContainer(new Mp4ReaderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(Root, file)));
            await using (ContainerSession reader = await engine.OpenContainerAsync(source, allocator, new()))
            {
                EncodedStreamInfo video = Assert.Single(reader.Streams);
                IVideoDecoderFactory[] factories = [new Vc3DecoderFactory(), new HuffYuvDecoderFactory(), new FfvHuffDecoderFactory(),
                    new UtVideoDecoderFactory(), new LagarithDecoderFactory()];
                IVideoDecoderFactory factory = factories.Single(candidate => candidate.CodecId == video.CodecId);
                using IMediaCodec<MediaPacket, VideoFrame> continuous = factory.Create(video, allocator);
                using IMediaCodec<MediaPacket, VideoFrame> sparse = factory.Create(video, allocator);
                Assert.IsAssignableFrom<IIntraFrameVideoDecoder>(sparse);
                for (int index = 0; index < 3; index++)
                {
                    using MediaPacket input = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                    Assert.Equal(CodecInputStatus.Accepted, continuous.TrySend(input));
                    using VideoFrame expected = continuous.Receive().Value;
                    if (index == 1) { continue; }
                    Assert.Equal(CodecInputStatus.Accepted, sparse.TrySend(input));
                    using VideoFrame actual = sparse.Receive().Value;
                    Assert.Equal(expected.Timestamp, actual.Timestamp);
                    Assert.Equal(expected.Duration, actual.Duration);
                    Assert.True(expected.Data.Span.SequenceEqual(actual.Data.Span));
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task SlowVc3DecodeDoesNotHoldBackInterleavedAudio()
        {
            byte[] pictures = await File.ReadAllBytesAsync(Path.Combine(Root, "vc3-lb.vc3"));
            int pictureBytes = pictures.Length / 3;
            TimeSpan timeout = TimeSpan.FromSeconds(15);
            TaskCompletionSource decoding = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using ManualResetEventSlim resume = new();
            using TestMemoryPool firstPicture = new(pictureBytes)
            {
                OnReturn = () =>
                {
                    decoding.SetResult();
                    if (!resume.Wait(timeout)) { throw new TimeoutException(); }
                }
            };
            MediaBufferAllocator first = new(pictureBytes, firstPicture);
            MediaBufferAllocator allocator = new(1024 * 1024);
            Vc3DecoderFactory factory = new();
            TimeBase clock = new(1, 25);
            EncodedStreamInfo video = new(3, MediaKind.Video, factory.CodecId, StreamFormats.Vc3, clock);
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(factory).AddAudioDecoder(new PcmDecoderFactory()).Build();
            await using ShortReadSource source = new([0, 1, 0, 2, 0, 3]);
            InterleavedContainer reader = new(source, allocator, (video, ReadPicture));
            reader.BeforeRead = token => reader.Reads == 1 ? decoding.Task.WaitAsync(timeout, token) : Task.CompletedTask;
            await using (LivePlaybackSession live = engine.OpenLivePlayback(reader, allocator, new() { EnableAudio = true }))
            {
                try
                {
                    for (byte sample = 1; sample <= 3; sample++)
                    {
                        using AudioFrame block = Assert.IsType<AudioFrame>(await live.ReadAudioAsync().AsTask().WaitAsync(timeout));
                        Assert.Equal(sample, block.GetPlane(0).Span[0]);
                    }
                    Assert.Equal(1, live.Statistics.SkippedVideoPackets);
                }
                finally
                {
                    resume.Set();
                }
                await live.Completion.WaitAsync(timeout);
                Assert.Equal(2, live.Statistics.DecodedFrames);
                using VideoFrame last = Assert.IsType<VideoFrame>(live.TakeLatest());
                using IMediaCodec<MediaPacket, VideoFrame> fresh = factory.Create(video, allocator);
                using MediaPacket packet = ReadPicture(2);
                Assert.Equal(CodecInputStatus.Accepted, fresh.TrySend(packet));
                using VideoFrame expected = fresh.Receive().Value;
                Assert.Equal(packet.PresentationTime, last.Timestamp);
                Assert.Equal(packet.Duration, last.Duration);
                Assert.True(expected.Data.Span.SequenceEqual(last.Data.Span));
            }
            Assert.Equal(0, first.AllocatedBytes);
            Assert.Equal(0, allocator.AllocatedBytes);

            MediaPacket ReadPicture(int index)
            {
                using WritableMediaBuffer storage = (index == 0 ? first : allocator).Allocate(pictureBytes);
                pictures.AsSpan(index * pictureBytes, pictureBytes).CopyTo(storage.Span);
                using MediaBuffer data = storage.Publish();
                return new(video.StreamIndex, data, new(index, clock), duration: new(1, clock));
            }
        }
    }
}
