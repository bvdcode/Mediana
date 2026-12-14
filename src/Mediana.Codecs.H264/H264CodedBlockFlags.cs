// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264CodedBlockFlags
    {
        // Each four-bit row holds four luma blocks or two Cb blocks followed by two Cr blocks.
        public const uint Luma = 0xFFFF;
        public const uint All = 0xFFFFFF;

        private const uint FirstLumaColumn = 0x1111;
        private const uint FirstChromaColumns = 0x55550000;
        private const uint FirstLumaRow = 0x000F;
        private const uint FirstChromaRow = FirstLumaRow << 16;
        private const uint ChromaOrigins = FirstChromaColumns & FirstChromaRow;

        public static bool Supports(H264SequenceParameterSet sequence) => sequence.ChromaArrayType is 0 or 1 or 2;

        public static int LumaIndex(int x, int y) => (y & 12) + ((x >> 2) & 3);

        public static int BlockIndex(int plane, int x, int y, int chromaHeight) => plane == 0
            ? LumaIndex(x, y)
            : 16 + ((plane - 1) << 1) + (y & (chromaHeight - 4)) + ((x >> 2) & 1);

        public static uint LeftBorder(uint neighbour) =>
            ((neighbour >> 3) & FirstLumaColumn) | ((neighbour >> 1) & FirstChromaColumns);

        // H.264 Table 6-4. A field visits alternate block rows in each of the two frame neighbours.
        public static uint FrameToFieldBorder(uint upper, uint lower, bool chroma422)
        {
            uint first = LeftBorder(upper);
            uint second = LeftBorder(lower);
            uint columns = chroma422 ? 1u | ChromaOrigins : 1u;
            uint rows = (first & columns) | ((first & (columns << 8)) >> 4) |
                ((second & columns) << 8) | ((second & (columns << 8)) << 4);
            return chroma422 ? rows : rows | (first & ChromaOrigins) | ((second & ChromaOrigins) << 4);
        }

        // A frame uses each left field block twice, starting halfway down for the bottom macroblock.
        public static uint FieldToFrameBorder(uint neighbour, int parity, bool chroma422)
        {
            uint source = LeftBorder(neighbour);
            uint half = source >> (8 * parity);
            uint columns = chroma422 ? 1u | ChromaOrigins : 1u;
            uint rows = (half & columns) | ((half & (columns << 4)) << 4);
            if (!chroma422)
            {
                rows |= (source >> (4 * parity)) & ChromaOrigins;
            }
            return rows | (rows << 4);
        }

        public static uint TopBorder(uint neighbour, bool chroma422 = false) =>
            ((neighbour >> 12) & FirstLumaRow) | ((neighbour >> (chroma422 ? 12 : 4)) & FirstChromaRow);

        public static uint InteriorLeft(uint flags) => (flags << 1) & ~(FirstLumaColumn | FirstChromaColumns);

        public static uint InteriorTop(uint flags, bool chroma422 = false) =>
            (flags << 4) & ((chroma422 ? uint.MaxValue : All) ^ (FirstLumaRow | FirstChromaRow));
    }
}
