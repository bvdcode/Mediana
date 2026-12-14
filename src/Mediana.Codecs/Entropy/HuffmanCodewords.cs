// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Entropy
{
    internal static class HuffmanCodewords
    {
        /// <summary>Index a binary tree with negative leaves by symbol. The low five bits hold the code length.</summary>
        public static uint[] FromTree(ReadOnlySpan<short> tree)
        {
            int count = 0;
            foreach (short node in tree)
            {
                count = Math.Max(count, -node);
            }
            uint[] codes = new uint[count];
            Visit(tree, 0, 0, 0, codes);
            return codes;
        }

        private static void Visit(ReadOnlySpan<short> tree, int node, uint code, int length, Span<uint> output)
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
