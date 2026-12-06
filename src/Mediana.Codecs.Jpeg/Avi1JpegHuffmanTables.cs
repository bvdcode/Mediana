// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Jpeg
{
    internal static class Avi1JpegHuffmanTables
    {
        private static readonly JpegHuffmanTable LumaDc = new(JpegEncodingTables.LumaDcCounts, JpegEncodingTables.DcSymbols);
        private static readonly JpegHuffmanTable ChromaDc = new(JpegEncodingTables.ChromaDcCounts, JpegEncodingTables.DcSymbols);
        private static readonly JpegHuffmanTable LumaAc = new(JpegEncodingTables.LumaAcCounts, JpegEncodingTables.LumaAcSymbols);
        private static readonly JpegHuffmanTable ChromaAc = new(JpegEncodingTables.ChromaAcCounts, JpegEncodingTables.ChromaAcSymbols);

        internal static JpegHuffmanTable Get(int index) => index switch
        {
            0 => LumaDc,
            1 => ChromaDc,
            4 => LumaAc,
            5 => ChromaAc,
            _ => throw new InvalidDataException("The AVI1 Motion JPEG Huffman table selector is invalid.")
        };
    }
}
