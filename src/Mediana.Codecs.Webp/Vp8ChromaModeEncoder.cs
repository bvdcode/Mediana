// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Vp8;

namespace Mediana.Codecs.Webp
{
    internal static class Vp8ChromaModeEncoder
    {
        internal static Vp8ChromaMode Select(ReadOnlySpan<byte> source, Vp8Reconstruction reconstruction, int x,
            bool firstRow, Span<byte> prediction)
        {
            Span<byte> top = stackalloc byte[16];
            Span<byte> left = stackalloc byte[16];
            Span<byte> corners = stackalloc byte[2];
            for (int plane = 0; plane < 2; plane++)
            {
                corners[plane] = reconstruction.ChromaNeighbors(plane + 1, x, firstRow, top.Slice(plane * 8, 8), left.Slice(plane * 8, 8));
            }
            return Vp8IntraSearch.Chroma(source, top, left, corners, !firstRow, x != 0, prediction);
        }
    }
}
