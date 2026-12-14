// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Aac
{
    internal static class AacHuffmanLookup
    {
        private static readonly int[][] books = CreateBooks();

        public static ReadOnlySpan<int> Get(int codebook) => books[codebook];

        private static int[][] CreateBooks()
        {
            int[][] result = new int[12][];
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = CreateBook(index);
            }
            return result;
        }

        private static int[] CreateBook(int codebook)
        {
            ReadOnlySpan<uint> codes = AacHuffmanCodes.Get(codebook);
            AacSpectralCodebook? book = codebook == 0 ? null : AacSpectralCodebook.Get(codebook);
            Span<int> tuple = stackalloc int[4];
            Span<byte> suffixes = stackalloc byte[codes.Length];
            for (int symbol = 0; symbol < codes.Length; symbol++)
            {
                suffixes[symbol] = (byte)(book?.Unpack(symbol, tuple) ?? 0);
            }
            int[] table = HuffmanPrefixTable.Allocate(codes, suffixes);
            for (int symbol = 0; symbol < codes.Length; symbol++)
            {
                int code = (int)(codes[symbol] >> 5);
                int signs = book?.Unpack(symbol, tuple) ?? 0;
                int length = (int)(codes[symbol] & HuffmanPrefixTable.LengthMask) + signs;
                int dimensions = book?.Dimensions ?? 0;
                int flags = codebook == 11 && (tuple[0] == 16 || tuple[1] == 16) ? HuffmanPrefixTable.Escape : 0;
                for (int mask = 0; mask < (1 << signs); mask++)
                {
                    int payload = dimensions == 0 ? symbol << 5 : HuffmanPrefixTable.PackSigned(tuple[..dimensions], signs, mask);
                    HuffmanPrefixTable.Fill(table, (code << signs) | mask, length, flags | payload);
                }
            }
            return table;
        }
    }
}
