// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using Mediana.Core.Video;
using Mediana.Images.Heif.Hevc;
using Mediana.Processing;

namespace Mediana.Images.Heif.Container
{
    internal static class AvifPictureRenderer
    {
        internal static void Render(VideoFrame frame, ImageCrop crop, ColorEncoding color, int depth, bool alpha,
            ChromaLocation location, ChromaUpsamplingFilter filter, Span<byte> pixels, CancellationToken cancellationToken)
        {
            int matrix = frame.Planes.Count == 1 || color.Matrix == 0 ? 1 : color.Matrix;
            ColorConversion conversion = new(depth, color.FullRange, matrix);
            if (depth == 8)
            {
                Render<byte>(frame, crop, color, depth, alpha, location, filter, conversion, conversion.ConvertRows, pixels, cancellationToken);
            }
            else
            {
                Render<ushort>(frame, crop, color, depth, alpha, location, filter, conversion, conversion.ConvertRows, pixels, cancellationToken);
            }
        }

        private static void Render<T>(VideoFrame frame, ImageCrop crop, ColorEncoding color, int depth, bool alpha,
            ChromaLocation location, ChromaUpsamplingFilter filter, ColorConversion conversion, ColorRowConverter<T> convert,
            Span<byte> pixels, CancellationToken cancellationToken)
            where T : unmanaged, IBinaryInteger<T>, IUnsignedNumber<T>
        {
            int maximum = (1 << depth) - 1;
            if (frame.Planes.Count == 1)
            {
                for (int y = 0; y < crop.Height; y++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ReadOnlySpan<T> input = Row<T>(frame, 0, y + crop.Top, crop);
                    Span<byte> output = OutputRow(pixels, crop.Width, y);
                    for (int x = 0; x < input.Length; x++)
                    {
                        int sample = int.CreateTruncating(input[x]);
                        byte value = alpha ? (byte)((sample * 255 + maximum / 2) / maximum) : conversion.Gray(sample);
                        output.Slice(x * 4, 3).Fill(value);
                        output[x * 4 + 3] = byte.MaxValue;
                    }
                }
                return;
            }

            PlanarVideoPixelFormat planar = (PlanarVideoPixelFormat)frame.Format.PixelFormat;
            if (color.Matrix == 0)
            {
                if (planar.HorizontalSubsampling != 1 || planar.VerticalSubsampling != 1)
                {
                    throw new InvalidDataException("AVIF identity matrix requires full-resolution color planes.");
                }
                RenderIdentity<T>(frame, crop, conversion, pixels, cancellationToken);
                return;
            }
            if (filter == ChromaUpsamplingFilter.NearestNeighbor ||
                (planar.HorizontalSubsampling == 1 && planar.VerticalSubsampling == 1))
            {
                RenderDirect(frame, crop, planar, convert, pixels, cancellationToken);
                return;
            }

            RenderFiltered(frame, crop, frame.Planes[1], planar, location, filter, maximum, convert, pixels, cancellationToken);
        }

        private static void RenderDirect<T>(VideoFrame frame, ImageCrop crop, PlanarVideoPixelFormat planar,
            ColorRowConverter<T> convert, Span<byte> pixels, CancellationToken cancellationToken) where T : unmanaged
        {
            int sampleBytes = planar.Planes[0].BytesPerElement;
            int lumaStride = frame.Planes[0].Stride / sampleBytes;
            int chromaStride = frame.Planes[1].Stride / sampleBytes;
            int subWidth = planar.HorizontalSubsampling;
            int subHeight = planar.VerticalSubsampling;
            int chromaLeft = crop.Left / subWidth;
            ColorPlaneLayout layout = new(crop.Width, 1, lumaStride, chromaStride, subWidth, subHeight, crop.Left % subWidth);
            for (int y = 0; y < crop.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int sourceY = y + crop.Top;
                int chromaY = sourceY / subHeight;
                ReadOnlySpan<T> cb = MemoryMarshal.Cast<byte, T>(frame.GetRow(1, chromaY))[chromaLeft..];
                ReadOnlySpan<T> cr = MemoryMarshal.Cast<byte, T>(frame.GetRow(2, chromaY))[chromaLeft..];
                convert(Row<T>(frame, 0, sourceY, crop), cb, cr, layout, OutputRow(pixels, crop.Width, y));
            }
        }

        private static void RenderIdentity<T>(VideoFrame frame, ImageCrop crop, ColorConversion conversion,
            Span<byte> pixels, CancellationToken cancellationToken) where T : unmanaged, IBinaryInteger<T>
        {
            for (int y = 0; y < crop.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int sourceY = y + crop.Top;
                ReadOnlySpan<T> green = Row<T>(frame, 0, sourceY, crop);
                ReadOnlySpan<T> blue = Row<T>(frame, 1, sourceY, crop);
                ReadOnlySpan<T> red = Row<T>(frame, 2, sourceY, crop);
                Span<byte> output = OutputRow(pixels, crop.Width, y);
                for (int x = 0; x < crop.Width; x++)
                {
                    output[x * 4] = conversion.Gray(int.CreateTruncating(red[x]));
                    output[x * 4 + 1] = conversion.Gray(int.CreateTruncating(green[x]));
                    output[x * 4 + 2] = conversion.Gray(int.CreateTruncating(blue[x]));
                    output[x * 4 + 3] = byte.MaxValue;
                }
            }
        }

        private static void RenderFiltered<T>(VideoFrame frame, ImageCrop crop, PlaneLayout chroma, PlanarVideoPixelFormat planar,
            ChromaLocation location, ChromaUpsamplingFilter filter, int maximum, ColorRowConverter<T> convert, Span<byte> pixels,
            CancellationToken cancellationToken) where T : unmanaged, IBinaryInteger<T>, IUnsignedNumber<T>
        {
            int sampleBytes = planar.Planes[0].BytesPerElement;
            ChromaUpsampler upsampler = new(chroma.RowBytes / sampleBytes, chroma.Height,
                planar.HorizontalSubsampling, planar.VerticalSubsampling, location, filter);
            FilteredColorRenderer.Render(Plane<T>(frame, 0), frame.Planes[0].Stride / sampleBytes,
                Plane<T>(frame, 1), chroma.Stride / sampleBytes, Plane<T>(frame, 2), frame.Planes[2].Stride / sampleBytes,
                crop, upsampler, maximum, convert, pixels, cancellationToken);
        }

        private static ReadOnlySpan<T> Row<T>(VideoFrame frame, int plane, int y, ImageCrop crop) where T : unmanaged =>
            MemoryMarshal.Cast<byte, T>(frame.GetRow(plane, y)).Slice(crop.Left, crop.Width);

        private static ReadOnlySpan<T> Plane<T>(VideoFrame frame, int plane) where T : unmanaged
        {
            PlaneLayout layout = frame.Planes[plane];
            return MemoryMarshal.Cast<byte, T>(frame.Data.Span.Slice(layout.Offset, checked((int)(layout.EndOffset - layout.Offset))));
        }

        private static Span<byte> OutputRow(Span<byte> pixels, int width, int y) => pixels.Slice(y * width * 4, width * 4);
    }
}
