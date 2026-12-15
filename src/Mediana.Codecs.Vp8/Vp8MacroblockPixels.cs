// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8MacroblockPixels
    {
        internal static void Read(VideoFrame input, int column, int row, Span<byte> output)
        {
            ReadOnlySpan<byte> data = input.Data.Span;
            for (int plane = 0; plane < 3; plane++)
            {
                PlaneLayout layout = input.Planes[plane];
                int size = plane == 0 ? 16 : 8;
                int x = column * size;
                int y = row * size;
                int count = Math.Min(size, layout.RowBytes - x);
                for (int line = 0; line < size; line++)
                {
                    int origin = layout.Offset + Math.Min(y + line, layout.Height - 1) * layout.Stride + x;
                    data.Slice(origin, count).CopyTo(output);
                    if (count < size)
                    {
                        output[count..size].Fill(output[count - 1]);
                    }
                    output = output[size..];
                }
            }
        }

        internal static void Store(Span<byte> picture, Vp8PictureLayout layout, int column, int row, ReadOnlySpan<byte> block)
        {
            for (int plane = 0; plane < 3; plane++)
            {
                int size = plane == 0 ? 16 : 8;
                int stride = plane == 0 ? layout.Stride : layout.Stride / 2;
                int offset = (row * stride + column) * size;
                for (int line = 0; line < size; line++)
                {
                    block[..size].CopyTo(picture[offset..]);
                    block = block[size..];
                    offset += stride;
                }
                picture = picture[(plane == 0 ? layout.LumaBytes : layout.ChromaBytes)..];
            }
        }

        internal static void Predict(ReadOnlySpan<byte> reference, Vp8PictureLayout layout, int x, int y, Vp8MotionVector motion, Span<byte> prediction)
        {
            int height = layout.LumaBytes / layout.Stride;
            Vp8InterPrediction.Predict(reference[..layout.LumaBytes], layout.Stride, height, x, y, motion, 0, prediction, 16, 16);
            Vp8MotionVector chroma = new(motion.X / 2, motion.Y / 2);
            for (int plane = 0; plane < 2; plane++)
            {
                ReadOnlySpan<byte> samples = reference.Slice(layout.LumaBytes + plane * layout.ChromaBytes, layout.ChromaBytes);
                Vp8InterPrediction.Predict(samples, layout.Stride / 2, height / 2, x / 2, y / 2, chroma, 0, prediction[(256 + plane * 64)..], 8, 8);
            }
        }

        internal static Vp8ChromaMode SelectChroma(ReadOnlySpan<byte> source, ReadOnlySpan<byte> picture, Vp8PictureLayout layout,
            int x, int y, Span<byte> prediction)
        {
            Span<byte> top = stackalloc byte[16];
            Span<byte> left = stackalloc byte[16];
            Span<byte> corners = stackalloc byte[2];
            for (int plane = 0; plane < 2; plane++)
            {
                ReadOnlySpan<byte> samples = picture.Slice(layout.LumaBytes + plane * layout.ChromaBytes, layout.ChromaBytes);
                corners[plane] = Vp8ChromaPrediction.Neighbors(samples, layout.Stride / 2, x / 2, y / 2, 8, top[(plane * 8)..], left[(plane * 8)..]);
            }
            return Vp8IntraSearch.Chroma(source[256..], top, left, corners, y > 0, x > 0, prediction[256..]);
        }
    }
}
