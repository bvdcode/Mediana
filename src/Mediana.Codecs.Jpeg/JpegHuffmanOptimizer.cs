// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Jpeg
{
    internal static class JpegHuffmanOptimizer
    {
        internal const int MaximumLength = 16;
        private const int ReservedSymbol = 256;
        private const int MaximumLeaves = ReservedSymbol + 1;
        private const int SymbolBits = 9;
        private const int SymbolMask = (1 << SymbolBits) - 1;

        internal static int Build(ReadOnlySpan<int> histogram, Span<byte> counts, Span<byte> symbols)
        {
            Span<ulong> leaves = stackalloc ulong[MaximumLeaves];
            int leafCount = 0;
            for (int symbol = 0; symbol < histogram.Length; symbol++)
            {
                int weight = histogram[symbol];
                if (weight != 0)
                {
                    leaves[leafCount++] = ((ulong)weight << SymbolBits) | (uint)symbol;
                }
            }
            if (leafCount == 0) { throw new InvalidOperationException("The JPEG entropy table contains no symbols."); }
            leaves[leafCount++] = (1u << SymbolBits) | ReservedSymbol;
            leaves = leaves[..leafCount];
            leaves.Sort();

            Span<int> lengthCounts = stackalloc int[MaximumLeaves];
            lengthCounts.Clear();
            int longest = CountLengths(leaves, lengthCounts);
            LimitLengths(lengthCounts, longest);

            // The terminal code is reserved so that padding bits cannot form a symbol.
            int terminal = Math.Min(longest, MaximumLength);
            while (lengthCounts[terminal] == 0) { terminal--; }
            lengthCounts[terminal]--;

            int leaf = leaves.Length - 1;
            int written = 0;
            for (int length = 1; length <= MaximumLength; length++)
            {
                int count = lengthCounts[length];
                counts[length - 1] = checked((byte)count);
                for (int code = 0; code < count; code++)
                {
                    int symbol = (int)leaves[leaf--] & SymbolMask;
                    if (symbol == ReservedSymbol) { symbol = (int)leaves[leaf--] & SymbolMask; }
                    symbols[written++] = (byte)symbol;
                }
            }
            return written;
        }

        private static int CountLengths(ReadOnlySpan<ulong> leaves, Span<int> counts)
        {
            int leafCount = leaves.Length;
            int branchCount = leafCount - 1;
            int nodeCount = leafCount + branchCount;
            Span<ulong> weights = stackalloc ulong[branchCount];
            Span<int> parents = stackalloc int[nodeCount - 1];
            int leaf = 0;
            int branch = 0;
            for (int index = 0; index < branchCount; index++)
            {
                int first = TakeLightest(leaves, weights[..index], ref leaf, ref branch, out ulong firstWeight);
                int second = TakeLightest(leaves, weights[..index], ref leaf, ref branch, out ulong secondWeight);
                weights[index] = firstWeight + secondWeight;
                int parent = leafCount + index;
                parents[first] = parent;
                parents[second] = parent;
            }

            Span<int> depths = stackalloc int[nodeCount];
            depths[^1] = 0;
            int longest = 0;
            for (int node = nodeCount - 2; node >= 0; node--)
            {
                int length = depths[parents[node]] + 1;
                depths[node] = length;
                if (node < leafCount)
                {
                    counts[length]++;
                    longest = Math.Max(longest, length);
                }
            }
            return longest;
        }

        private static int TakeLightest(ReadOnlySpan<ulong> leaves, ReadOnlySpan<ulong> weights,
            ref int leaf, ref int branch, out ulong weight)
        {
            if (leaf < leaves.Length && (branch == weights.Length || (leaves[leaf] >> SymbolBits) <= weights[branch]))
            {
                weight = leaves[leaf] >> SymbolBits;
                return leaf++;
            }
            weight = weights[branch];
            return leaves.Length + branch++;
        }

        private static void LimitLengths(Span<int> counts, int longest)
        {
            // T.81 Annex K.2 adjusts the tree in pairs while preserving the number of leaves.
            for (int length = longest; length > MaximumLength; length--)
            {
                while (counts[length] != 0)
                {
                    int shorter = length - 2;
                    while (counts[shorter] == 0) { shorter--; }
                    counts[length] -= 2;
                    counts[length - 1]++;
                    counts[shorter + 1] += 2;
                    counts[shorter]--;
                }
            }
        }
    }
}
