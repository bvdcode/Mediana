// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Mp3
{
    internal static class Mp3HuffmanCodes
    {
        private static readonly uint[][] codes = MapTrees(static table => HuffmanCodewords.FromTree(Mp3HuffmanTables.Get(table)));

        public static ReadOnlySpan<byte> PairTables => [1, 2, 3, 5, 6, 7, 8, 9, 10, 11, 12, 13, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31];
        public static ReadOnlySpan<byte> Linbits => [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 6, 8, 10, 13, 4, 5, 6, 7, 8, 9, 11, 13];

        public static ReadOnlySpan<uint> Get(int table) => codes[table];

        public static T[] MapTrees<T>(Func<int, T> build)
        {
            T[] result = new T[34];
            foreach (int table in PairTables)
            {
                int index = table switch
                {
                    >= 16 and <= 23 => 16,
                    >= 24 and <= 31 => 24,
                    _ => table
                };
                result[table] = table == index ? build(table) : result[index];
            }
            result[32] = build(32);
            result[33] = build(33);
            return result;
        }
    }
}
