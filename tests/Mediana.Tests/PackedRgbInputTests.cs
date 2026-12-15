// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Vp8;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class PackedRgbInputTests
    {
        [Theory]
        [InlineData(1, 1)]
        [InlineData(4, 3)]
        [InlineData(17, 5)]
        [InlineData(48, 32)]
        public void PreparationAndDirectWritesMatchForEveryPaddedInputLayout(int width, int height)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            using VideoFrame rgba = RgbVideoConversionTests.Input(width, height, allocator);
            RgbVideoConversionOptions options = new() { Range = ColorRange.Full };
            using VideoPreparationSequence sequence = new(rgba.Format, VideoDisplayMatrix.Identity, allocator, new() { RgbConversion = options });
            using VideoFrame reference = sequence.Apply(rgba);
            byte[] expected = reference.Data.ToArray();
            using Vp8Encoder encoder = new Vp8EncoderFactory().Create(reference.Format, new(1, 1000), allocator);
            byte[] packet = KeyFrame(encoder, reference);
            foreach ((VideoPixelFormat pixels, PackedRgbLayout layout) in Layouts())
            {
                using VideoFrame source = Reorder(rgba, pixels, layout, allocator);
                byte[] buffer = new byte[width * height * 4];
                PackedRgbWriter.Write(source, buffer, width * 4, PackedRgbLayout.Rgba32);
                for (int y = 0; y < height; y++)
                {
                    Assert.True(rgba.GetRow(0, y).SequenceEqual(buffer.AsSpan(y * width * 4, width * 4)));
                }
                using VideoFrame frame = sequence.Apply(source);
                Assert.Equal(expected, frame.Data.ToArray());
                Assert.Equal(packet, KeyFrame(encoder, frame));
                byte[] direct = new byte[expected.Length];
                RgbaToYuv420 converter = new(source.Format, options, new(1));
                converter.Write(source, direct);
                Assert.Equal(expected, direct);
                Assert.Throws<ArgumentException>(() => converter.Write(source, direct.AsSpan(1)));
                Assert.ThrowsAny<OperationCanceledException>(() => converter.Write(source, direct, new CancellationToken(true)));
            }
        }

        [Fact]
        public void TransparentPackedInputsRequireCompositingEvenInsideVectorGroups()
        {
            MediaBufferAllocator allocator = new(4096);
            using VideoFrame rgba = RgbVideoConversionTests.Input(8, 4, allocator, transparent: true);
            foreach ((VideoPixelFormat pixels, PackedRgbLayout layout) in Layouts())
            {
                using VideoFrame source = Reorder(rgba, pixels, layout, allocator);
                RgbaToYuv420 converter = new(source.Format, new(), allocator);
                long baseline = allocator.AllocatedBytes;
                if (layout is PackedRgbLayout.Rgba32 or PackedRgbLayout.Bgra32 or PackedRgbLayout.Argb32 or PackedRgbLayout.Abgr32)
                {
                    Assert.Throws<NotSupportedException>(() => converter.Apply(source));
                }
                else
                {
                    using VideoFrame frame = converter.Apply(source);
                }
                Assert.Equal(baseline, allocator.AllocatedBytes);
            }
        }

        [Fact]
        public void AlphaFirstInterpolationWeightsTheColorChannelsOnly()
        {
            MediaBufferAllocator allocator = new(4096);
            VideoFormat format = new(1, 2, VideoPixelFormat.Argb32, VideoColorInfo.Srgb, null, null, VideoScanMode.TopField, 3);
            using WritableMediaBuffer pixels = allocator.Allocate(8);
            new byte[] { 0, 255, 0, 0, 254, 5, 60, 170 }.CopyTo(pixels.Span);
            using MediaBuffer data = pixels.Publish();
            using VideoFrame field = new(format, data, format.CreateTightLayout());
            using VideoFrame full = VideoFieldInterpolator.Apply(field, 3, allocator);
            Assert.Equal(new byte[] { 127, 5, 60, 170 }, full.GetRow(0, 1).ToArray());
        }

        private static byte[] KeyFrame(Vp8Encoder encoder, VideoFrame input)
        {
            encoder.RequestKeyFrame();
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
            using MediaPacket packet = encoder.Receive().Value;
            Assert.True(packet.IsKeyFrame);
            return packet.Data.ToArray();
        }

        private static VideoFrame Reorder(VideoFrame rgba, VideoPixelFormat pixels, PackedRgbLayout layout, MediaBufferAllocator allocator)
        {
            VideoFormat format = new(rgba.Format.Width, rgba.Format.Height, pixels, rgba.Format.Color, rgba.Format.SampleAspectRatio);
            int row = format.Width * pixels.Planes[0].BytesPerElement;
            PlaneLayout plane = new(9, row + 7, row, format.Height);
            using WritableMediaBuffer storage = allocator.Allocate(checked((int)plane.EndOffset));
            storage.Span.Fill(42);
            PackedRgbWriter.Write(rgba, storage.Span[plane.Offset..], plane.Stride, layout);
            using MediaBuffer buffer = storage.Publish();
            return new(format, buffer, [plane], rgba.Timestamp, rgba.Duration);
        }

        private static (VideoPixelFormat, PackedRgbLayout)[] Layouts() =>
        [
            (VideoPixelFormat.Rgb24, PackedRgbLayout.Rgb24),
            (VideoPixelFormat.Bgr24, PackedRgbLayout.Bgr24),
            (VideoPixelFormat.Bgra32, PackedRgbLayout.Bgra32),
            (VideoPixelFormat.Rgba32, PackedRgbLayout.Rgba32),
            (VideoPixelFormat.Argb32, PackedRgbLayout.Argb32),
            (VideoPixelFormat.Abgr32, PackedRgbLayout.Abgr32),
            (VideoPixelFormat.Rgbx32, PackedRgbLayout.Rgbx32),
            (VideoPixelFormat.Bgrx32, PackedRgbLayout.Bgrx32),
            (VideoPixelFormat.Xrgb32, PackedRgbLayout.Xrgb32),
            (VideoPixelFormat.Xbgr32, PackedRgbLayout.Xbgr32)
        ];
    }
}
