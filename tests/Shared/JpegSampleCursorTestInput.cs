// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    internal static class JpegSampleCursorTestInput
    {
        public static void Verify()
        {
            foreach (int reduction in new[] { 1, 2, 4, 8 }) { Verify(reduction); }
            VerifyCenteredRgba();
        }

        private static void VerifyCenteredRgba()
        {
            Random random = new(460);
            foreach (int reduction in new[] { 1, 2, 4, 8 })
                foreach (int width in new[] { 1, 2, 15, 17, 18, 19, 20, 33, 35, 65 })
                    foreach (int height in new[] { 1, 2, 3, 5 })
                        foreach (int maximumY in new[] { 1, 2 })
                        {
                            int chromaWidth = (width + 1) / 2;
                            int chromaHeight = (height + maximumY - 1) / maximumY;
                            JpegComponent luma = CreateComponent(random, 1, 2, maximumY, reduction, width, height);
                            JpegComponent cb = CreateComponent(random, 2, 1, 1, reduction, chromaWidth, chromaHeight);
                            JpegComponent cr = CreateComponent(random, 3, 1, 1, reduction, chromaWidth, chromaHeight);
                            JpegSampleLayout layout = new(width, height, 2, maximumY, [luma, cb, cr]);
                            byte[] actual = Enumerable.Repeat((byte)0x9c, width * height * 4 + 7).ToArray();
                            JpegPixelWriter.Write(layout, actual, JpegColorSpace.YCbCr, CancellationToken.None);
                            for (int y = 0; y < height; y++)
                            {
                                JpegSampleCursor ySamples = new(layout, luma, 0, y, OrthogonalTransform.Identity, true);
                                JpegSampleCursor cbSamples = new(layout, cb, 0, y, OrthogonalTransform.Identity, true);
                                JpegSampleCursor crSamples = new(layout, cr, 0, y, OrthogonalTransform.Identity, true);
                                for (int x = 0; x < width; x++)
                                {
                                    int luminance = ySamples.ReadNext();
                                    int blueDifference = cbSamples.ReadNext() - 128;
                                    int redDifference = crSamples.ReadNext() - 128;
                                    int r = luminance + ((91881 * redDifference + 32768) >> 16);
                                    int g = luminance - ((22554 * blueDifference + 46802 * redDifference + 32768) >> 16);
                                    int b = luminance + ((116130 * blueDifference + 32768) >> 16);
                                    ReadOnlySpan<byte> pixel = actual.AsSpan((y * width + x) * 4, 4);
                                    if (pixel[0] != Math.Clamp(r, 0, 255) || pixel[1] != Math.Clamp(g, 0, 255) ||
                                        pixel[2] != Math.Clamp(b, 0, 255) || pixel[3] != 255)
                                    {
                                        throw new InvalidDataException($"JPEG RGBA differed from the sample cursor at {x},{y} in a {width}x{height} layout with chroma factors 2x{maximumY} and reduction {reduction}.");
                                    }
                                }
                            }
                            if (actual.AsSpan(width * height * 4).ContainsAnyExcept((byte)0x9c))
                            {
                                throw new InvalidDataException("JPEG RGBA touched the destination tail.");
                            }
                        }
        }

        private static JpegComponent CreateComponent(Random random, byte id, int horizontal, int vertical, int reduction,
            int width, int height)
        {
            int stride = width + 5;
            byte[] samples = new byte[stride * height];
            random.NextBytes(samples);
            return new(id, horizontal, vertical, 0, reduction)
            {
                SampleWidth = width,
                SampleHeight = height,
                SampleStride = stride,
                Samples = samples
            };
        }

        private static void Verify(int reduction)
        {
            (int A, int B, int C, int D)[] transforms = [(1, 0, 0, 1), (-1, 0, 0, 1), (-1, 0, 0, -1), (1, 0, 0, -1),
                (0, 1, 1, 0), (0, 1, -1, 0), (0, -1, -1, 0), (0, -1, 1, 0)];
            foreach (int width in new[] { 1, 5, 13 })
                foreach (int height in new[] { 1, 7, 9 })
                    for (int maximumX = 1; maximumX <= 4; maximumX++)
                        for (int maximumY = 1; maximumY <= 4; maximumY++)
                            for (int horizontal = 1; horizontal <= maximumX; horizontal++)
                                for (int vertical = 1; vertical <= maximumY; vertical++)
                                {
                                    int columns = (width * horizontal + maximumX - 1) / maximumX;
                                    int rows = (height * vertical + maximumY - 1) / maximumY;
                                    int stride = columns + 3;
                                    byte[] samples = new byte[stride * rows];
                                    for (int index = 0; index < samples.Length; index++) { samples[index] = (byte)((index * 97 + 37) % 256); }
                                    JpegComponent component = new(1, horizontal, vertical, 0, reduction)
                                    { SampleWidth = columns, SampleHeight = rows, SampleStride = stride, Samples = samples };
                                    JpegSampleLayout layout = new(width, height, maximumX, maximumY, [component]);
                                    foreach ((int a, int b, int c, int d) in transforms)
                                    {
                                        OrthogonalTransform transform = OrthogonalTransform.FromMatrix(new(a, b, 0, c, d, 0, 0, 0, 1));
                                        int outputWidth = transform.SwapsAxes ? height : width;
                                        int outputHeight = transform.SwapsAxes ? width : height;
                                        foreach (bool centered in new[] { false, true })
                                        {
                                            for (int y = 0; y < outputHeight; y++)
                                            {
                                                JpegSampleCursor cursor = new(layout, component, transform.SourceX(0, y, width), transform.SourceY(0, y, height),
                                                    transform, centered);
                                                for (int x = 0; x < outputWidth; x++)
                                                {
                                                    int sx = transform.SourceX(x, y, width), sy = transform.SourceY(x, y, height);
                                                    int expected = Reference(samples, stride, columns, rows, sx, sy, horizontal, vertical, maximumX, maximumY, centered, reduction);
                                                    int actual = cursor.ReadNext();
                                                    if (expected != actual)
                                                    {
                                                        throw new InvalidDataException($"JPEG sample cursor changed {width}x{height}, factors {horizontal}/{maximumX} {vertical}/{maximumY}, at {sx},{sy}: {expected} != {actual}.");
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
        }

        private static int Reference(byte[] samples, int stride, int columns, int rows, int x, int y,
            int horizontal, int vertical, int maximumX, int maximumY, bool centered, int reduction)
        {
            if (horizontal == maximumX && vertical == maximumY) { return samples[y * stride + x]; }
            int dx = 2 * reduction * maximumX, dy = 2 * reduction * maximumY;
            int nx = (2 * reduction * x + reduction - 1) * horizontal - (reduction - 1) * maximumX - (centered ? maximumX - horizontal : 0);
            int ny = (2 * reduction * y + reduction - 1) * vertical - (reduction - 1) * maximumY - (centered ? maximumY - vertical : 0);
            int left = (int)Math.Floor((double)nx / dx), top = (int)Math.Floor((double)ny / dy);
            int fx = nx - left * dx, fy = ny - top * dy;
            int sum = 0;
            for (int j = 0; j < 2; j++)
                for (int i = 0; i < 2; i++)
                {
                    int xx = Math.Clamp(left + i, 0, columns - 1), yy = Math.Clamp(top + j, 0, rows - 1);
                    int wx = i == 0 ? dx - fx : fx, wy = j == 0 ? dy - fy : fy;
                    sum += samples[yy * stride + xx] * wx * wy;
                }
            return (sum + dx * dy / 2) / (dx * dy);
        }
    }
}
