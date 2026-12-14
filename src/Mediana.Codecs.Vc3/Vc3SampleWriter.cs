// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.Transforms;
using Mediana.Core.Video;

namespace Mediana.Codecs.Vc3
{
    internal readonly struct Vc3SampleWriter(Vc3PictureLayout picture, int precision, int field)
    {
        internal int Maximum { get; } = (1 << precision) - 1;

        internal void WriteBlock(Span<byte> pixels, int column, int row, Vc3BlockPosition block, bool fieldMacroblock,
            int planeIndex, ReadOnlySpan<int> coefficients, ulong nonzero)
        {
            PlaneLayout plane = picture.Planes[planeIndex];
            VideoPlaneFormat planeFormat = picture.PixelFormat.Planes[planeIndex];
            int x = column * (16 / planeFormat.HorizontalSubsampling) + block.X;
            int fieldStride = field < 0 ? 1 : 2;
            int y = (row * (16 / planeFormat.VerticalSubsampling) + (fieldMacroblock ? block.Y / 8 : block.Y)) * fieldStride;
            int stride = plane.Stride * (fieldMacroblock ? 2 : fieldStride);
            int offset = plane.Offset + (y + Math.Max(0, field)) * plane.Stride + x * planeFormat.BytesPerElement;
            if (precision == 8)
            {
                BlockInverseDct8x8.Write(coefficients, pixels[offset..], stride, intra: true, nonzero);
            }
            else
            {
                BlockInverseDct8x8.WriteIntra(coefficients, MemoryMarshal.Cast<byte, ushort>(pixels[offset..]),
                    stride / sizeof(ushort), Maximum, nonzero);
            }
        }

        internal void WriteAlpha(Span<byte> pixels, ReadOnlySpan<ushort> alpha, int column, int row)
        {
            PlaneLayout target = picture.Planes[3];
            Span<ushort> destination = MemoryMarshal.Cast<byte, ushort>(
                pixels[(target.Offset + row * 16 * target.Stride + column * 16 * sizeof(ushort))..]);
            for (int y = 0; y < 16; y++)
            {
                alpha.Slice(y * 16, 16).CopyTo(destination.Slice(y * target.Stride / sizeof(ushort), 16));
            }
        }

        internal void ConvertToRgb(Span<byte> pixels, int column, int row)
        {
            PlaneLayout green = picture.Planes[0], blue = picture.Planes[1], red = picture.Planes[2];
            for (int y = 0; y < 16; y++)
            {
                int rowIndex = row * 16 + y;
                if (precision == 8)
                {
                    Span<byte> u = pixels.Slice(green.Offset + rowIndex * green.Stride + column * 16, 16);
                    Span<byte> v = pixels.Slice(blue.Offset + rowIndex * blue.Stride + column * 16, 16);
                    Span<byte> luma = pixels.Slice(red.Offset + rowIndex * red.Stride + column * 16, 16);
                    for (int x = 0; x < 16; x++)
                    {
                        (int g, int b, int r) = Convert(luma[x], u[x], v[x]);
                        u[x] = (byte)g;
                        v[x] = (byte)b;
                        luma[x] = (byte)r;
                    }
                }
                else
                {
                    Span<ushort> u = MemoryMarshal.Cast<byte, ushort>(pixels.Slice(green.Offset + rowIndex * green.Stride + column * 32, 32));
                    Span<ushort> v = MemoryMarshal.Cast<byte, ushort>(pixels.Slice(blue.Offset + rowIndex * blue.Stride + column * 32, 32));
                    Span<ushort> luma = MemoryMarshal.Cast<byte, ushort>(pixels.Slice(red.Offset + rowIndex * red.Stride + column * 32, 32));
                    for (int x = 0; x < 16; x++)
                    {
                        (int g, int b, int r) = Convert(luma[x], u[x], v[x]);
                        u[x] = (ushort)g;
                        v[x] = (ushort)b;
                        luma[x] = (ushort)r;
                    }
                }
            }
        }

        private (int Green, int Blue, int Red) Convert(int luma, int cb, int cr)
        {
            int midpoint = 1 << (precision - 1);
            int u = cb - midpoint;
            int v = cr - midpoint;
            int g = luma - ((12276 * u + 30679 * v + 32768) >> 16);
            int b = luma + ((121609 * u + 32768) >> 16);
            int r = luma + ((103206 * v + 32768) >> 16);
            return (Math.Clamp(g, 0, Maximum), Math.Clamp(b, 0, Maximum), Math.Clamp(r, 0, Maximum));
        }
    }
}
