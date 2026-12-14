// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Aac
{
    internal static class AacHuffmanCodes
    {
        private static readonly uint[][] codes = CreateCodes();

        public static ReadOnlySpan<uint> Get(int codebook) => codes[codebook];

        private static uint[][] CreateCodes()
        {
            uint[][] result = new uint[12][];
            for (int book = 0; book < result.Length; book++)
            {
                result[book] = HuffmanCodewords.FromTree(AacHuffmanTables.Get(book));
            }
            return result;
        }
    }
}
