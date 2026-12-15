// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Jpeg;
using Mediana.Containers;
using Mediana.Containers.Avi;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class MjpegEncodingTests
    {
        [Fact]
        public void FailedPoolReturnDuringGrowthReleasesTheNewPacketStorageAndAllowsRetry()
        {
            using VideoFrame frame = CreateFrame(VideoChromaSampling.Sampling444, new(1024 * 1024));
            using FailingReturnMemoryPool pool = new(JpegFrameEncoding.BatchCapacity);
            MediaBufferAllocator allocator = new(2 * 1024 * 1024, pool);
            JpegEncodingOptions settings = new() { ChromaSampling = VideoChromaSampling.Sampling444, Quality = 100 };
            using IMediaEncoder<VideoFrame> encoder = new MjpegEncoderFactory(settings).Create(frame.Format, new(1, 30), allocator);

            Assert.Throws<IOException>(() => encoder.TrySend(frame));
            Assert.Equal(17024, allocator.AllocatedBytes);
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
            using (MediaPacket packet = encoder.Receive().Value)
            {
                Assert.True(packet.Data.Length > JpegFrameEncoding.BatchCapacity);
            }
            encoder.CompleteInput();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(VideoChromaSampling.Monochrome)]
        [InlineData(VideoChromaSampling.Sampling420)]
        [InlineData(VideoChromaSampling.Sampling422)]
        [InlineData(VideoChromaSampling.Sampling444)]
        public async Task ProgressiveJpegPicturesKeepPayloadsAndExactTimingThroughIndexedAvi(VideoChromaSampling sampling)
        {
            MediaBufferAllocator allocator = new(2 * 1024 * 1024);
            using (VideoFrame sourceFrame = CreateFrame(sampling, allocator))
            {
                TimeBase clock = new(1001, 30000);
                MediaDuration duration = new(1, clock);
                JpegEncodingOptions settings = new() { ChromaSampling = sampling, Quality = 90 };
                using IMediaEncoder<VideoFrame> encoder = new MjpegEncoderFactory(settings).Create(sourceFrame.Format, new(1, 90000), allocator, 7);
                using MemoryStream single = new();
                await JpegEncoder.EncodeAsync(sourceFrame, single, allocator, settings);
                byte[] jpeg = single.ToArray();
                using MemoryStream output = new();
                await using (IContainerWriter writer = new AviWriterFactory().Create(output, [encoder.Stream], allocator))
                {
                    Assert.Equal(0, output.Length);
                    using VideoFrame firstFrame = sourceFrame.WithTiming(new(1, new(1, 3)), duration);
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(firstFrame));
                    Assert.Equal(CodecInputStatus.OutputRequired, encoder.TrySend(firstFrame));
                    using MediaPacket first = encoder.Receive().Value;
                    Assert.True(first.IsKeyFrame);
                    Assert.Equal(jpeg, first.Data.ToArray());
                    await writer.WritePacketAsync(first);

                    using VideoFrame secondFrame = sourceFrame.WithTiming(new(33003, new(1, 90000)), new(3003, new(1, 90000)));
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(secondFrame));
                    using MediaPacket second = encoder.Receive().Value;
                    Assert.Equal(jpeg, second.Data.ToArray());
                    long lastPosition = output.Position;
                    using MediaPacket gap = second.RetainWithTiming(new(12002, new(1, 30000)), null, duration);
                    await Assert.ThrowsAsync<InvalidDataException>(() => writer.WritePacketAsync(gap).AsTask());
                    Assert.Equal(lastPosition, output.Position);
                    await writer.WritePacketAsync(second);
                    encoder.CompleteInput();
                    Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
                    await writer.CompleteAsync();
                    Assert.Equal(output.Length, output.Position);
                }
                output.Position = 0;
                await using RandomAccessStreamByteSource source = new(output);
                await using IContainerReader reader = await new AviReaderFactory().OpenAsync(source, allocator);
                EncodedStreamInfo stream = Assert.Single(reader.Streams);
                Assert.Equal(clock, stream.TimeBase);
                using IMediaCodec<MediaPacket, VideoFrame> decoder = new MjpegDecoderFactory().Create(stream, allocator);
                for (int index = 0; index < 2; index++)
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                    Assert.Equal(0, packet.StreamIndex);
                    Assert.Equal(new MediaTimestamp(index, clock), packet.PresentationTime);
                    Assert.Equal(duration, packet.Duration);
                    Assert.True(packet.IsKeyFrame);
                    Assert.Equal(jpeg, packet.Data.ToArray());
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                    using VideoFrame decoded = decoder.Receive().Value;
                    Assert.Equal(sourceFrame.Format.Width, decoded.Format.Width);
                    Assert.Equal(sourceFrame.Format.Height, decoded.Format.Height);
                }
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(VideoChromaSampling.Sampling420)]
        [InlineData(VideoChromaSampling.Sampling422)]
        public void MotionJpegOverRtpRecoversOnThePictureFollowingPacketLoss(VideoChromaSampling sampling)
        {
            MediaBufferAllocator allocator = new(2 * 1024 * 1024);
            using (VideoFrame source = CreateFrame(sampling, allocator))
            {
                TimeBase clock = new(1, 90000);
                JpegEncodingOptions settings = new() { ChromaSampling = sampling, Quality = 87 };
                using IMediaEncoder<VideoFrame> encoder = new MjpegEncoderFactory(settings).Create(source.Format, clock, allocator);
                RtpPayloadDescription payload = new(26, MediaKind.Video, "JPEG", 90000, 1)
                {
                    Width = source.Format.Width,
                    Height = source.Format.Height
                };
                RtpPacketWriter writer = new(26, 45, 65533);
                using RtpTrackReceiver receiver = new(26, new RtpJpegDepacketizerFactory().Create(payload, 0, allocator)!);
                using IMediaCodec<MediaPacket, VideoFrame> decoder = new MjpegDecoderFactory().Create(receiver.Stream, allocator);
                byte[] buffer = new byte[1200];
                for (int index = 0; index < 3; index++)
                {
                    int time = index * 3003;
                    using VideoFrame input = source.WithTiming(new(time, clock), new(3003, clock));
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                    using MediaPacket encoded = encoder.Receive().Value;
                    RtpJpegPacketizer sender = new(encoded.Data.Span);
                    int fragment = 0;
                    while (writer.TryWriteVideo(ref sender, (uint)time, buffer, out int size))
                    {
                        fragment++;
                        if (index == 1 && fragment == 2)
                        {
                            continue;
                        }
                        Assert.True(RtpPacket.TryParse(buffer.AsMemory(0, size), out RtpPacket packet));
                        Assert.True(receiver.Push(packet));
                    }
                    Assert.True(fragment > 2);
                    if (index == 1)
                    {
                        Assert.Null(receiver.Read());
                        continue;
                    }
                    using MediaPacket received = Assert.IsType<MediaPacket>(receiver.Read());
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(received));
                    using VideoFrame decoded = decoder.Receive().Value;
                    Assert.Equal(input.Timestamp, decoded.Timestamp);
                    Assert.Equal(input.Format.Width, decoded.Format.Width);
                    Assert.Equal(input.Format.Height, decoded.Format.Height);
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static VideoFrame CreateFrame(VideoChromaSampling sampling, MediaBufferAllocator allocator)
        {
            VideoPixelFormat layout = sampling switch
            {
                VideoChromaSampling.Monochrome => VideoPixelFormat.Gray8,
                VideoChromaSampling.Sampling420 => VideoPixelFormat.Yuv420P8,
                VideoChromaSampling.Sampling422 => VideoPixelFormat.Yuv422P8,
                VideoChromaSampling.Sampling444 => VideoPixelFormat.Yuv444P8,
                _ => throw new ArgumentOutOfRangeException(nameof(sampling))
            };
            VideoFormat format = new(153, 115, layout, JpegEncoder.GetComponentColor(sampling), SampleAspectRatio.Square);
            PlaneLayout[] planes = format.CreateTightLayout();
            PlaneLayout last = planes[^1];
            using WritableMediaBuffer writable = allocator.Allocate(last.Offset + last.Stride * last.Height);
            Random random = new(44);
            random.NextBytes(writable.Span);
            using MediaBuffer buffer = writable.Publish();
            return new(format, buffer, planes);
        }
    }
}
