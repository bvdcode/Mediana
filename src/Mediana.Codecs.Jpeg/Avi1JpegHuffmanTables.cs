// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Jpeg;

namespace Mediana.Codecs.Jpeg
{
    internal static class Avi1JpegHuffmanTables
    {
        private static readonly JpegHuffmanTable LumaDc = new(JpegStandardTables.LumaDcCounts, JpegStandardTables.DcSymbols);
        private static readonly JpegHuffmanTable ChromaDc = new(JpegStandardTables.ChromaDcCounts, JpegStandardTables.DcSymbols);
        private static readonly JpegHuffmanTable LumaAc = new(JpegStandardTables.LumaAcCounts, JpegStandardTables.LumaAcSymbols);
        private static readonly JpegHuffmanTable ChromaAc = new(JpegStandardTables.ChromaAcCounts, JpegStandardTables.ChromaAcSymbols);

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
