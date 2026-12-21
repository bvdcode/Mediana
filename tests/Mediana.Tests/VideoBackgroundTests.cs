// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class VideoBackgroundTests
    {
        private static readonly VideoBackgroundColor Background = new(30, 121, 232);

        [Fact]
        public void PackedAndPlanarAlphaMatchOpaqueReferenceAcrossVectorAndTailPixels()
        {
            const int width = 257;
            const int height = 2;
            byte[] source = new byte[width * height * 4];
            byte[] expected = new byte[source.Length];
            byte[] background = [Background.Red, Background.Green, Background.Blue];
            for (int i = 0; i < source.Length; i += 4)
            {
                int alpha = (i / 4) % 256;
                source[i + 3] = (byte)alpha;
                expected[i + 3] = 255;
                for (int c = 0; c < 3; c++)
                {
                    int component = (i * 11 + c * 31) % 256;
                    source[i + c] = (byte)component;
                    expected[i + c] = (byte)Math.Round((component * alpha + background[c] * (255 - alpha)) / 255d);
                }
            }

            MediaBufferAllocator allocator = new(64 * 1024);
            PlanarVideoPixelFormat pixels = new("gbra", PlanarColorModel.Gbr, 8, 1, 1, 16);
            int[] channels = [1, 2, 0, 3];
            using (VideoFrame opaque = RgbaFrame.CopyFrom(expected, width, height, VideoColorInfo.Srgb, allocator))
            using (VideoFrame packed = RgbaFrame.CopyFrom(source, width, height, VideoColorInfo.Srgb, allocator))
            using (VideoFrame planar = PlanarSrgbTests.Create(new(width, height, pixels, VideoColorInfo.Srgb), allocator,
                (plane, x, y) => source[(y * width + x) * 4 + channels[plane]] * (plane == 3 ? 257 : 1)))
            using (VideoFrame reference = new RgbaToYuv420(opaque.Format, new(), allocator).Apply(opaque))
            {
                foreach (VideoFrame input in new[] { packed, planar })
                {
                    using VideoPreparation preparation = new(input.Format, VideoDisplayMatrix.Identity, allocator,
                        new() { BackgroundColor = Background, RgbConversion = new() });
                    using VideoFrame frame = preparation.Apply(input);
                    Assert.Equal(reference.Data.ToArray(), frame.Data.ToArray());
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void YuvaUsesAverageCoverageOfVisiblePixelsAndIndependentAlphaDepth()
        {
            MediaBufferAllocator allocator = new(4096);
            PlanarVideoPixelFormat pixels = new("yuva", PlanarColorModel.Yuv, 10, 2, 2, 16);
            VideoColorInfo color = new(Matrix: MatrixCoefficients.Bt709, Range: ColorRange.Limited, ChromaLocation: ChromaLocation.Left);
            using (VideoFrame input = PlanarSrgbTests.Create(new(3, 3, pixels, color), allocator,
                (plane, x, _) => plane switch
                {
                    0 => 940,
                    1 => 288,
                    2 => 736,
                    3 => x == 0 ? 65535 : 0,
                    _ => throw new ArgumentOutOfRangeException(nameof(plane))
                }))
            using (VideoPreparation preparation = new(input.Format, VideoDisplayMatrix.Identity, allocator,
                new() { BackgroundColor = VideoBackgroundColor.Black, OutputPixelFormat = VideoPixelFormat.Yuv420P8 }))
            using (VideoFrame output = preparation.Apply(input))
            {
                Assert.Equal(new byte[] { 235, 16, 16 }, output.GetRow(0, 0).ToArray());
                Assert.Equal(new byte[] { 100, 128 }, output.GetRow(1, 0).ToArray());
                Assert.Equal(new byte[] { 156, 128 }, output.GetRow(2, 1).ToArray());
                Assert.Throws<NotSupportedException>(() => new VideoPreparation(input.Format, VideoDisplayMatrix.Identity, allocator));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void TransparentYuvaUsesSourceMatrixAndRangeForTheBackground()
        {
            MediaBufferAllocator allocator = new(4096);
            VideoColorInfo color = new(Matrix: MatrixCoefficients.Bt601, Range: ColorRange.Limited, ChromaLocation: ChromaLocation.Center);
            using (VideoFrame input = PlanarSrgbTests.Create(new(2, 2, VideoPixelFormat.Yuva420P8, color), allocator,
                (plane, _, _) => plane == 3 ? 0 : 100))
            using (VideoPreparation preparation = new(input.Format, VideoDisplayMatrix.Identity, allocator,
                new() { BackgroundColor = new(255, 0, 0) }))
            using (VideoFrame result = preparation.Apply(input))
            {
                Assert.Equal(new byte[] { 81, 81, 81, 81, 90, 240 }, result.Data.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
