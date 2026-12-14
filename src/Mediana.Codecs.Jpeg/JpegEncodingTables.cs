// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Formats.Jpeg.JpegStandardTables;

namespace Mediana.Codecs.Jpeg
{
    internal static class JpegEncodingTables
    {
        internal static readonly uint[] LumaDc = Codes(LumaDcCounts, DcSymbols);
        internal static readonly uint[] LumaAc = Codes(LumaAcCounts, LumaAcSymbols);
        internal static readonly uint[] ChromaDc = Codes(ChromaDcCounts, DcSymbols);
        internal static readonly uint[] ChromaAc = Codes(ChromaAcCounts, ChromaAcSymbols);

        private static uint[] Codes(ReadOnlySpan<byte> counts, ReadOnlySpan<byte> symbols)
        {
            uint[] result = new uint[256];
            WriteCodes(counts, symbols, result);
            return result;
        }

        internal static void WriteCodes(ReadOnlySpan<byte> counts, ReadOnlySpan<byte> symbols, Span<uint> result)
        {
            uint code = 0;
            int index = 0;
            for (int length = 1; length <= 16; length++)
            {
                for (int i = 0; i < counts[length - 1]; i++) { result[symbols[index++]] = (uint)(length << 16) | code++; }
                code <<= 1;
            }
        }
    }
}
