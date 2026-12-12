// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Ffv1;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Tests
{
    public class Ffv1EncoderTests
    {
        private static readonly TimeBase Clock = new(1001, 30000);

        [Theory]
        [InlineData("420", 17, 11)]
        [InlineData("420", 1281, 1025)]
        [InlineData("422", 1281, 15)]
        [InlineData("444", 1039, 5)]
        [InlineData("411", 1281, 9)]
        public void IndependentPicturesRecoverAllSamplesAndTiming(string sampling, int width, int height)
        {
            VideoPixelFormat layout = sampling switch
            {
                "420" => VideoPixelFormat.Yuv420P8,
                "422" => VideoPixelFormat.Yuv422P8,
                "444" => VideoPixelFormat.Yuv444P8,
                "411" => VideoPixelFormat.Yuv411P8,
                _ => throw new ArgumentOutOfRangeException(nameof(sampling))
            };
            VideoFormat format = new(width, height, layout, sampleAspectRatio: new(4, 3));
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            using IMediaEncoder<VideoFrame> encoder = new Ffv1EncoderFactory().Create(format, Clock, allocator, 2);
            Assert.NotEmpty(Ffv1StreamConfiguration.Read(encoder.Stream.Configuration).ExtraData.ToArray());

            using (VideoFrame input = CreateFrame(format, allocator, 10))
            {
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                Assert.Equal(CodecInputStatus.OutputRequired, encoder.TrySend(input));
                using MediaPacket packet = encoder.Receive().Value;
                Assert.Equal(2, packet.StreamIndex);
                Assert.True(packet.IsKeyFrame);
                Assert.Equal(input.Timestamp, packet.PresentationTime);
                Assert.Equal(input.Timestamp, packet.DecodeTime);
                Assert.Equal(input.Duration, packet.Duration);

                using IMediaCodec<MediaPacket, VideoFrame> decoder = new Ffv1DecoderFactory().Create(encoder.Stream, allocator);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                    using VideoFrame decoded = decoder.Receive().Value;
                    Assert.Equal(input.Timestamp, decoded.Timestamp);
                    Assert.Equal(input.Duration, decoded.Duration);
                    Assert.Equal(format.SampleAspectRatio, decoded.Format.SampleAspectRatio);
                    Assert.Equal(layout, decoded.Format.PixelFormat);
                    Assert.True(input.Data.Span.SequenceEqual(decoded.Data.Span));
                    decoder.Reset();
                }
                encoder.CompleteInput();
                Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void RangeHeaderKeepsTheLargestSupportedInteger()
        {
            SampleAspectRatio ratio = new(int.MaxValue, int.MaxValue - 1);
            VideoFormat format = new(16, 16, VideoPixelFormat.Yuv420P8, sampleAspectRatio: ratio);
            MediaBufferAllocator allocator = new(128 * 1024);
            using IMediaEncoder<VideoFrame> encoder = new Ffv1EncoderFactory().Create(format, Clock, allocator);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new Ffv1DecoderFactory().Create(encoder.Stream, allocator);
            using VideoFrame input = CreateFrame(format, allocator, 0);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
            using MediaPacket packet = encoder.Receive().Value;
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
            using VideoFrame frame = decoder.Receive().Value;
            Assert.Equal(ratio, frame.Format.SampleAspectRatio);
            Assert.True(input.Data.Span.SequenceEqual(frame.Data.Span));
        }

        [Fact]
        public void BudgetFailureAndCancellationReleasePartialEncodingAndPermitRetry()
        {
            VideoFormat format = new(64, 33, VideoPixelFormat.Yuv420P8);
            MediaBufferAllocator allocator = new(64 * 1024);
            using VideoFrame input = CreateFrame(format, new(64 * 1024), -2);
            using IMediaEncoder<VideoFrame> encoder = new Ffv1EncoderFactory().Create(format, Clock, allocator);
            Assert.Throws<OperationCanceledException>(() => encoder.TrySend(input, new(true)));
            Assert.Equal(0, allocator.AllocatedBytes);
            using (WritableMediaBuffer pressure = allocator.Allocate(56 * 1024))
            {
                Assert.Throws<MediaMemoryLimitException>(() => encoder.TrySend(input));
                Assert.Equal(56 * 1024, allocator.AllocatedBytes);
            }
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
            encoder.Reset();
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
        }

        internal static VideoFrame CreateFrame(VideoFormat format, MediaBufferAllocator allocator, int index)
        {
            PlaneLayout[] layout = format.CreateTightLayout();
            using WritableMediaBuffer owner = allocator.Allocate(checked((int)layout[^1].EndOffset));
            new Random(index).NextBytes(owner.Span);
            using MediaBuffer data = owner.Publish();
            return new(format, data, layout, new(index, Clock), new(1, Clock));
        }
    }
}
