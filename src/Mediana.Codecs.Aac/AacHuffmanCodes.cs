// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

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
                ReadOnlySpan<short> tree = AacHuffmanTables.Get(book);
                int count = 0;
                foreach (short node in tree)
                {
                    count = Math.Max(count, -node);
                }
                result[book] = new uint[count];
                Visit(tree, 0, 0, 0, result[book]);
            }
            return result;
        }

        private static void Visit(ReadOnlySpan<short> tree, int node, uint code, int length, uint[] output)
        {
            if (node < 0)
            {
                output[-node - 1] = (code << 5) | (uint)length;
                return;
            }
            Visit(tree, tree[node * 2], code << 1, length + 1, output);
            Visit(tree, tree[node * 2 + 1], (code << 1) | 1, length + 1, output);
        }
    }
}
