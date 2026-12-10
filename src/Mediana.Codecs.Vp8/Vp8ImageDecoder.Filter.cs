// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vp8
{
    internal static partial class Vp8ImageDecoder
    {
        private static void Filter(Span<byte> y, Span<byte> u, Span<byte> v, int stride, int columns, int rows,
            ReadOnlySpan<byte> filters, Vp8FrameHeader header, int reconstructedPlanes, CancellationToken token)
        {
            int filteredPlanes = header.SimpleFilter ? 1 : reconstructedPlanes;
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    token.ThrowIfCancellationRequested();
                    int offset = (row * columns + column) * 2, level = filters[offset];
                    if (level == 0) { continue; }
                    int inner = level;
                    if (header.Sharpness != 0) { inner = Math.Min(inner >> (header.Sharpness > 4 ? 2 : 1), 9 - header.Sharpness); }
                    inner = Math.Max(1, inner); int hev = level >= 40 ? 2 : level >= 15 ? 1 : 0;
                    if (!header.KeyFrame && level >= 20) { hev++; }
                    for (int plane = 0; plane < filteredPlanes; plane++)
                    {
                        Span<byte> data = plane switch { 0 => y, 1 => u, 2 => v, _ => throw new InvalidDataException("Invalid VP8 plane.") };
                        int size = plane == 0 ? 16 : 8, pitch = plane == 0 ? stride : stride / 2, start = row * size * pitch + column * size;
                        if (column > 0) { Vp8LoopFilter.Apply(data, start, 1, pitch, size, 2 * (level + 2) + inner, inner, hev, true, header.SimpleFilter); }
                        if (filters[offset + 1] != 0)
                        {
                            for (int x = 4; x < size; x += 4) { Vp8LoopFilter.Apply(data, start + x, 1, pitch, size, 2 * level + inner, inner, hev, false, header.SimpleFilter); }
                        }
                        if (row > 0) { Vp8LoopFilter.Apply(data, start, pitch, 1, size, 2 * (level + 2) + inner, inner, hev, true, header.SimpleFilter); }
                        if (filters[offset + 1] != 0)
                        {
                            for (int line = 4; line < size; line += 4) { Vp8LoopFilter.Apply(data, start + line * pitch, pitch, 1, size, 2 * level + inner, inner, hev, false, header.SimpleFilter); }
                        }
                    }
                }
            }
        }
    }
}
