// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class PackedRgbWriterTests
    {
        [Theory]
        [InlineData(PackedRgbLayout.Rgb24, "RGB")]
        [InlineData(PackedRgbLayout.Bgr24, "BGR")]
        [InlineData(PackedRgbLayout.Rgba32, "RGBA")]
        [InlineData(PackedRgbLayout.Bgra32, "BGRA")]
        [InlineData(PackedRgbLayout.Argb32, "ARGB")]
        [InlineData(PackedRgbLayout.Abgr32, "ABGR")]
        [InlineData(PackedRgbLayout.Rgbx32, "RGBX")]
        [InlineData(PackedRgbLayout.Bgrx32, "BGRX")]
        [InlineData(PackedRgbLayout.Xrgb32, "XRGB")]
        [InlineData(PackedRgbLayout.Xbgr32, "XBGR")]
        public void RepacksStraightAlphaAndPreservesUnusedBytes(PackedRgbLayout layout, string order)
        {
            const int Width = 19;
            const int Height = 3;
            int stride = Width * order.Length + 7;
            VideoFormat format = new(Width, Height, VideoPixelFormat.Rgba32);
            using VideoFrame input = PaddedFrame(format);
            byte[] output = new byte[stride * Height - 7];
            new Random(3456).NextBytes(output);
            byte[] expected = output.ToArray();
            for (int y = 0; y < Height; y++)
            {
                ReadOnlySpan<byte> source = input.GetRow(0, y);
                for (int x = 0; x < Width; x++)
                {
                    for (int channel = 0; channel < order.Length; channel++)
                    {
                        int index = "RGBA".IndexOf(order[channel]);
                        if (index >= 0)
                        {
                            expected[y * stride + x * order.Length + channel] = source[x * 4 + index];
                        }
                    }
                }
            }

            PackedRgbWriter.Write(input, output, stride, layout);
            Assert.Equal(expected, output);
        }

        [Theory]
        [InlineData(MatrixCoefficients.Bt601, ColorRange.Limited, 2, 2)]
        [InlineData(MatrixCoefficients.Bt709, ColorRange.Full, 1, 1)]
        [InlineData(MatrixCoefficients.Bt2020NonConstant, ColorRange.Limited, 2, 1)]
        [InlineData(MatrixCoefficients.Fcc, ColorRange.Full, 4, 1)]
        [InlineData(MatrixCoefficients.Smpte240M, ColorRange.Limited, 4, 4)]
        public void YuvRowsMatchTheReferenceMatrixAtOddSizes(MatrixCoefficients matrix, ColorRange range, int h, int v)
        {
            VideoColorInfo color = new(Matrix: matrix, Range: range);
            PlanarVideoPixelFormat layout = new("yuv", PlanarColorModel.Yuv, 8, h, v);
            YuvRgbMatrix reference = YuvRgbMatrix.Create(matrix, range);
            for (int width = 1; width <= 33; width++)
            {
                VideoFormat format = new(width, 9, layout, color);
                using VideoFrame input = PaddedFrame(format);
                int stride = width * 4 + 5;
                byte[] output = new byte[stride * format.Height];
                PackedRgbWriter.Write(input, output, stride, PackedRgbLayout.Abgr32);
                for (int row = 0; row < format.Height; row++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        (double r, double g, double b) = reference.Convert(input.GetRow(0, row)[x],
                            input.GetRow(1, row / v)[x / h], input.GetRow(2, row / v)[x / h]);
                        int start = row * stride + 4 * x;
                        Assert.Equal(255, output[start]);
                        AssertChannel(b, output[start + 1]);
                        AssertChannel(g, output[start + 2]);
                        AssertChannel(r, output[start + 3]);
                    }
                    Assert.Equal(new byte[5], output.AsSpan(row * stride + width * 4, 5).ToArray());
                }
            }
        }

        [Theory]
        [InlineData(VideoScanMode.TopFieldFirst)]
        [InlineData(VideoScanMode.BottomFieldFirst)]
        public void InterleavedRowsKeepChromaFromTheSameField(VideoScanMode scan)
        {
            VideoFormat format = new(9, 6, VideoPixelFormat.Yuv420P8, null, null, null, scan);
            using VideoFrame frame = PaddedFrame(format);
            VideoColorInfo color = new(Matrix: MatrixCoefficients.Bt601, Range: ColorRange.Limited);
            byte[] packed = new byte[9 * 6 * 3];
            PackedRgbWriter.Write(frame, packed, 27, PackedRgbLayout.Bgr24, color);

            int[] indices = [0, 1, 0, 1, 2, 3];
            YuvRgbMatrix matrix = YuvRgbMatrix.Create(color.Matrix, color.Range);
            for (int row = 0; row < indices.Length; row++)
            {
                for (int x = 0; x < 9; x++)
                {
                    (double r, double g, double b) = matrix.Convert(frame.GetRow(0, row)[x],
                        frame.GetRow(1, indices[row])[x / 2], frame.GetRow(2, indices[row])[x / 2]);
                    int position = row * 27 + x * 3;
                    AssertChannel(b, packed[position]);
                    AssertChannel(g, packed[position + 1]);
                    AssertChannel(r, packed[position + 2]);
                }
            }
        }

        [Fact]
        public void ContainerColorOverridesCodecLabelsUnlessTheCallerSuppliesAnInterpretation()
        {
            VideoColorInfo codec = new(Matrix: MatrixCoefficients.Bt601, Range: ColorRange.Limited);
            CicpColorDescription description = new(1, 1, 1, true);
            VideoFormat format = new(17, 3, VideoPixelFormat.Yuv420P8, codec, null, description);
            using VideoFrame input = PaddedFrame(format);
            byte[] output = new byte[17 * 3 * 4];
            byte[] expected = new byte[output.Length];
            PackedRgbWriter.Write(input, output, 68, PackedRgbLayout.Rgba32);
            PackedRgbWriter.Write(input, expected, 68, PackedRgbLayout.Rgba32,
                new VideoColorInfo(Matrix: MatrixCoefficients.Bt709, Range: ColorRange.Full));
            Assert.Equal(expected, output);
            PackedRgbWriter.Write(input, output, 68, PackedRgbLayout.Rgba32, codec);
            Assert.NotEqual(expected, output);
        }

        [Fact]
        public void ValidatesTheEntireWriteBeforeTouchingTheDestination()
        {
            using VideoFrame frame = PaddedFrame(new VideoFormat(8, 4, VideoPixelFormat.Yuv420P8));
            byte[] output = new byte[96];
            Assert.Throws<ArgumentOutOfRangeException>(() => PackedRgbWriter.Write(frame, output, 23, PackedRgbLayout.Rgb24));
            Assert.Throws<ArgumentException>(() => PackedRgbWriter.Write(frame, output.AsSpan(1), 24, PackedRgbLayout.Rgb24));
            Assert.Throws<ArgumentOutOfRangeException>(() => PackedRgbWriter.Write(frame, output, 24, (PackedRgbLayout)999));
            Assert.Throws<NotSupportedException>(() => PackedRgbWriter.Write(frame, output, 24, PackedRgbLayout.Rgb24));
            Assert.Throws<OperationCanceledException>(() =>
                PackedRgbWriter.Write(frame, output, 24, PackedRgbLayout.Rgb24, cancellationToken: new CancellationToken(true)));
            Assert.Equal(new byte[96], output);
        }

        private static void AssertChannel(double expected, byte actual) =>
            Assert.InRange(Math.Abs(Math.Clamp(expected, 0, 1) * 255 - actual), 0, 0.501);

        private static VideoFrame PaddedFrame(VideoFormat format)
        {
            PlaneLayout[] planes = format.CreateTightLayout();
            int size = 3;
            for (int i = 0; i < planes.Length; i++)
            {
                planes[i] = planes[i] with { Offset = size, Stride = planes[i].RowBytes + 7 };
                size = (int)planes[i].EndOffset;
            }
            MediaBufferAllocator allocator = new(size);
            using WritableMediaBuffer writable = allocator.Allocate(size);
            new Random(709).NextBytes(writable.Span);
            using MediaBuffer buffer = writable.Publish();
            return new VideoFrame(format, buffer, planes);
        }
    }
}
