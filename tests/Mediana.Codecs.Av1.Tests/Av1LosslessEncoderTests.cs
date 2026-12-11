// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Av1.Tests
{
    public class Av1LosslessEncoderTests
    {
        [Theory]
        [InlineData(1, 1, true)]
        [InlineData(7, 3, false)]
        [InlineData(8, 8, true)]
        [InlineData(13, 19, false)]
        [InlineData(65, 67, false)]
        [InlineData(113, 93, true)]
        public void EncodesIndependentPicturesWithExactVisibleSamples(int width, int height, bool monochrome)
        {
            VideoColorInfo color = new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709,
                ColorRange.Full, monochrome ? ChromaLocation.Unspecified : ChromaLocation.Left);
            VideoFormat format = new(width, height, monochrome ? VideoPixelFormat.Gray8 : VideoPixelFormat.Yuv420P8, color, new(4, 3));
            TimeBase clock = new(1, 24000);
            MediaBufferAllocator allocator = new(64 * 1024 * 1024);
            using (IMediaEncoder<VideoFrame> encoder = new Av1LosslessEncoderFactory().Create(format, clock, allocator, 2))
            using (IMediaCodec<MediaPacket, VideoFrame> decoder = new Av1DecoderFactory().Create(encoder.Stream, allocator))
            {
                Av1CodecConfigurationRecord config = Av1CodecConfigurationRecord.Read(encoder.Stream.Configuration.Span);
                Assert.Equal(0, config.Profile);
                Assert.Equal(8, config.BitDepth);
                Assert.Equal(monochrome, config.Monochrome);
                for (int index = 0; index < 3; index++)
                {
                    using VideoFrame original = CreateFrame(format, clock, allocator, index);
                    Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(original));
                    Assert.Equal(CodecInputStatus.OutputRequired, encoder.TrySend(original));
                    using MediaPacket packet = encoder.Receive().Value;
                    Assert.Equal(2, packet.StreamIndex);
                    Assert.True(packet.IsKeyFrame);
                    Assert.Equal(original.Timestamp, packet.PresentationTime);
                    Assert.Equal(original.Timestamp, packet.DecodeTime);
                    Assert.Equal(original.Duration, packet.Duration);
                    decoder.Reset();
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                    using VideoFrame decoded = decoder.Receive().Value;
                    Assert.Equal(original.Timestamp, decoded.Timestamp);
                    Assert.Equal(original.Duration, decoded.Duration);
                    Assert.Equal(original.Format.SampleAspectRatio, decoded.Format.SampleAspectRatio);
                    Assert.Equal(color, decoded.Format.Color);
                    for (int plane = 0; plane < original.Planes.Count; plane++)
                    {
                        for (int row = 0; row < original.Planes[plane].Height; row++)
                        {
                            Assert.True(original.GetRow(plane, row).SequenceEqual(decoded.GetRow(plane, row)), $"Plane {plane}, row {row}.");
                        }
                    }
                }
                encoder.CompleteInput();
                Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void ResetAndCancellationReleaseOnlyEncoderOwnedPackets()
        {
            VideoFormat format = new(65, 41, VideoPixelFormat.Yuv420P8);
            TimeBase clock = new(1, 25);
            MediaBufferAllocator allocator = new(64 * 1024 * 1024);
            using VideoFrame input = CreateFrame(format, clock, allocator, 1);
            using IMediaEncoder<VideoFrame> encoder = new Av1LosslessEncoderFactory().Create(format, clock, allocator);
            long frameBytes = allocator.AllocatedBytes;
            using CancellationTokenSource cancelled = new();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => encoder.TrySend(input, cancelled.Token));
            Assert.Equal(frameBytes, allocator.AllocatedBytes);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
            using MediaPacket received = encoder.Receive().Value;
            long ownedBytes = allocator.AllocatedBytes;
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
            encoder.Reset();
            Assert.Equal(ownedBytes, allocator.AllocatedBytes);
            Assert.False(received.Data.IsEmpty);
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
        }

        [Fact]
        public void FailedPacketGrowthReleasesTheBufferAndAllowsAnotherPicture()
        {
            VideoFormat format = new(113, 93, VideoPixelFormat.Yuv420P8);
            TimeBase clock = new(1, 25);
            MediaBufferAllocator pictures = new(64 * 1024);
            MediaBufferAllocator packets = new(4096);
            using IMediaEncoder<VideoFrame> encoder = new Av1LosslessEncoderFactory().Create(format, clock, packets);
            using VideoFrame detailed = CreateFrame(format, clock, pictures, 1);
            using VideoFrame flat = CreateFrame(format, clock, pictures, 0);
            Assert.Throws<MediaMemoryLimitException>(() => encoder.TrySend(detailed));
            Assert.Equal(0, packets.AllocatedBytes);
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(flat));
            using (MediaPacket packet = encoder.Receive().Value)
            {
                Assert.False(packet.Data.IsEmpty);
            }
            Assert.Equal(0, packets.AllocatedBytes);
        }

        internal static VideoFrame CreateFrame(VideoFormat format, TimeBase clock, MediaBufferAllocator allocator, int frame)
        {
            PlaneLayout[] planes = format.CreateTightLayout();
            PlaneLayout last = planes[^1];
            using WritableMediaBuffer writable = allocator.Allocate(last.Offset + last.Stride * last.Height);
            Span<byte> samples = writable.Span;
            for (int index = 0; index < samples.Length; index++)
            {
                samples[index] = frame switch
                {
                    0 => 128,
                    1 => (byte)(index * 29 + (index / 11) * 31),
                    _ => (byte)((index % 13) < 6 ? 0 : 255)
                };
            }
            using MediaBuffer data = writable.Publish();
            return new(format, data, planes, new(frame * 1001, clock), new(1001, clock));
        }
    }
}
