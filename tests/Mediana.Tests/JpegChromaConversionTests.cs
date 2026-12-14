// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;

namespace Mediana.Tests
{
    public class JpegChromaConversionTests
    {
        [Fact]
        public void CenteredPairsMatchScalarColorRoundingForEveryChromaCombination()
        {
            const int width = 35;
            const int rows = 256;
            const int stride = width * 4 + 5;
            JpegComponent luma = Plane(width, 2);
            JpegComponent cb = Plane((width + 1) / 2, 1);
            JpegComponent cr = Plane((width + 1) / 2, 1);
            JpegSampleLayout layout = new(width, rows, 2, 1, [luma, cb, cr]);
            byte[] pixels = new byte[stride * rows];
            byte[] expected = new byte[pixels.Length];
            for (int row = 0; row < rows; row++)
            {
                cb.Samples.Span.Slice(row * cb.SampleStride, cb.SampleStride).Fill((byte)row);
                for (int x = 0; x < width; x++)
                {
                    luma.Samples.Span[row * width + x] = (byte)((x * 17 + row) & 255);
                }
            }
            for (int red = 0; red < 256; red++)
            {
                cr.Samples.Span.Fill((byte)red);
                Assert.True(JpegYcbcrWriter.TryWriteCentered(layout, pixels, stride, default));
                for (int row = 0; row < rows; row++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        Span<byte> pixel = expected.AsSpan(row * stride + x * 4, 4);
                        JpegYcbcrWriter.WriteRgb(pixel, luma.Samples.Span[row * width + x], row, red);
                        pixel[3] = 255;
                    }
                }
                Assert.Equal(expected, pixels);
            }

            static JpegComponent Plane(int columns, int horizontal) => new(1, horizontal, 1, 0, 1)
            {
                SampleWidth = columns,
                SampleHeight = rows,
                SampleStride = columns,
                Samples = new byte[columns * rows]
            };
        }
    }
}
