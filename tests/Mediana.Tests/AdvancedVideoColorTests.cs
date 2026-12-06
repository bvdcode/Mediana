// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;
using Mediana.Codecs.Png;
using Mediana.Containers.Mp4;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class AdvancedVideoColorTests
    {
        [Theory]
        [InlineData(MatrixCoefficients.Bt2020Constant, ColorPrimaries.Bt2020, ColorRange.Limited, 33835, 25662, 43129, 46530, 30146, 19005)]
        [InlineData(MatrixCoefficients.Bt2020Constant, ColorPrimaries.Bt2020, ColorRange.Full, 29563, 42665, 25861, 17694, 31457, 45219)]
        [InlineData(MatrixCoefficients.ChromaticityConstant, ColorPrimaries.Bt709, ColorRange.Limited, 32956, 26079, 42916, 46530, 30146, 19005)]
        [InlineData(MatrixCoefficients.ChromaticityConstant, ColorPrimaries.Bt709, ColorRange.Full, 30360, 42513, 25636, 17694, 31457, 45219)]
        public void ConstantLuminanceMatchesTheOriginalEncodedRgb(MatrixCoefficients matrix, ColorPrimaries primaries,
            ColorRange range, ushort y, ushort cb, ushort cr, ushort r, ushort g, ushort b)
        {
            MediaBufferAllocator allocator = new(1024);
            VideoColorInfo yuv = new(primaries, TransferFunction.Bt709, matrix, range, ChromaLocation.Center);
            VideoColorInfo rgb = new(primaries, TransferFunction.Bt709, MatrixCoefficients.Rgb, ColorRange.Full);
            using VideoFrame source = Sample(allocator, PlanarColorModel.Yuv, yuv, y, cb, cr);
            using VideoFrame reference = Sample(allocator, PlanarColorModel.Gbr, rgb, g, b, r);
            using VideoFrame preview = SrgbPreview.Fit(source, VideoDisplayMatrix.Identity, 1, 1, allocator);
            using VideoFrame expected = SrgbConverter.Apply(reference, allocator);
            AssertPixelsMatch(expected, preview);
        }

        [Theory]
        [InlineData(MatrixCoefficients.ICtCp, TransferFunction.Pq, ColorRange.Limited, 37605, 38075, 41432, 44052, 35037, 39489)]
        [InlineData(MatrixCoefficients.ICtCp, TransferFunction.Hlg, ColorRange.Full, 53170, 41013, 34217, 56095, 49393, 61404)]
        [InlineData(MatrixCoefficients.IptC2, TransferFunction.Pq, ColorRange.Limited, 37633, 42890, 33003, 44052, 35037, 39489)]
        public void PerceptualMatricesToneMapTheRecoveredLinearRgb(MatrixCoefficients matrix, TransferFunction transfer,
            ColorRange range, ushort y, ushort cb, ushort cr, ushort r, ushort g, ushort b)
        {
            MediaBufferAllocator allocator = new(1024);
            VideoColorInfo yuv = new(ColorPrimaries.Bt2020, transfer, matrix, range, ChromaLocation.Center);
            VideoColorInfo rgb = new(ColorPrimaries.Bt2020, transfer, MatrixCoefficients.Rgb, ColorRange.Full);
            using VideoFrame source = Sample(allocator, PlanarColorModel.Yuv, yuv, y, cb, cr);
            using VideoFrame reference = Sample(allocator, PlanarColorModel.Gbr, rgb, g, b, r);
            Assert.Throws<NotSupportedException>(() => SrgbPreview.Fit(source, VideoDisplayMatrix.Identity, 1, 1, allocator));
            HdrToneMappingOptions toneMapping = new();
            using VideoFrame preview = SrgbPreview.FitWithColorPolicy(source, null, toneMapping,
                VideoDisplayMatrix.Identity, 1, 1, allocator);
            using VideoFrame expected = SrgbConverter.ApplyWithColorPolicy(reference, null, toneMapping, allocator);
            AssertPixelsMatch(expected, preview);
        }

        [Fact]
        public void LogTransferAndYCgCoCanBeUsedTogether()
        {
            MediaBufferAllocator allocator = new(1024);
            VideoColorInfo yuv = new(ColorPrimaries.Bt709, TransferFunction.Log100, MatrixCoefficients.YCgCo, ColorRange.Full, ChromaLocation.Center);
            VideoColorInfo rgb = new(ColorPrimaries.Bt709, TransferFunction.Log100, MatrixCoefficients.Rgb, ColorRange.Full);
            using VideoFrame source = Sample(allocator, PlanarColorModel.Yuv, yuv, 28330, 34310, 39193);
            using VideoFrame reference = Sample(allocator, PlanarColorModel.Gbr, rgb, 29872, 20363, 33213);
            using VideoFrame preview = SrgbPreview.Fit(source, VideoDisplayMatrix.Identity, 1, 1, allocator);
            using VideoFrame expected = SrgbConverter.Apply(reference, allocator);
            AssertPixelsMatch(expected, preview);
        }

        [Fact]
        public async Task Mp4PreviewPreservesDeclaredLogTransferAndYCgCoMatrix()
        {
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory())
                .AddVideoDecoder(new H264DecoderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Mp4TestData.PathFor("avc-log100-ycgco.mp4")));
            await using VideoSession video = await engine.OpenVideoAsync(source, 0);
            using VideoFrame frame = Assert.IsType<VideoFrame>(await video.ReadFrameAsync());
            MediaBufferAllocator allocator = new(long.MaxValue);

            VideoColorInfo color = SdrPreviewColorPolicy.Resolve(frame.Format);
            Assert.Equal(TransferFunction.Log100, color.Transfer);
            Assert.Equal(MatrixCoefficients.YCgCo, color.Matrix);
            using VideoFrame preview = SrgbPreview.Fit(frame, color, VideoDisplayMatrix.Identity, 32, 32, allocator);
            using MemoryStream png = new();
            await new PngImageEncoder().EncodeAsync(preview, png, allocator);

            using VideoFrame decoded = await new PngImageDecoder().DecodeAsync(png.ToArray(), new(), allocator);
            Assert.Equal((32, 24), (decoded.Format.Width, decoded.Format.Height));
            Assert.Equal(VideoColorInfo.Srgb, decoded.Format.Color);
            Assert.Equal(preview.Data.ToArray(), decoded.Data.ToArray());
        }

        private static VideoFrame Sample(MediaBufferAllocator allocator, PlanarColorModel model, VideoColorInfo color,
            ushort first, ushort second, ushort third)
        {
            string pixelFormatId = model switch
            {
                PlanarColorModel.Yuv => "yuv444p16",
                PlanarColorModel.Gbr => "gbrp16",
                _ => throw new ArgumentOutOfRangeException(nameof(model))
            };
            PlanarVideoPixelFormat pixelFormat = new(pixelFormatId, model, 16);
            VideoFormat format = new(1, 1, pixelFormat, color, SampleAspectRatio.Square);
            PlaneLayout[] planes = format.CreateTightLayout();
            using WritableMediaBuffer writable = allocator.Allocate(checked((int)planes[^1].EndOffset));
            Span<ushort> samples = MemoryMarshal.Cast<byte, ushort>(writable.Span);
            samples[0] = first;
            samples[1] = second;
            samples[2] = third;
            using MediaBuffer data = writable.Publish();
            return new(format, data, planes);
        }

        private static void AssertPixelsMatch(VideoFrame expected, VideoFrame actual)
        {
            ReadOnlySpan<byte> reference = expected.GetRow(0, 0);
            ReadOnlySpan<byte> rendered = actual.GetRow(0, 0);
            for (int channel = 0; channel < 3; channel++)
            {
                Assert.InRange(Math.Abs(reference[channel] - rendered[channel]), 0, 1);
            }
            Assert.Equal(byte.MaxValue, rendered[3]);
            Assert.Equal(VideoColorInfo.Srgb, actual.Format.Color);
        }
    }
}
