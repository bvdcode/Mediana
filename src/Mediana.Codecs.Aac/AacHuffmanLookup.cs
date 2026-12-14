// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Aac
{
    internal static class AacHuffmanLookup
    {
        private const int PrefixBits = 9;
        private const int PrefixCount = 1 << PrefixBits;
        private const int Secondary = 1 << 15;
        public const int Escape = 1 << 14;
        private static readonly int[][] books = CreateBooks();

        public static ReadOnlySpan<int> Get(int codebook) => books[codebook];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Lookup(ReadOnlySpan<int> table, uint word)
        {
            int entry = table[(int)(word >> (32 - PrefixBits))];
            if ((entry & Secondary) != 0)
            {
                int suffix = (int)((word << PrefixBits) >> (entry & 31));
                entry = table[(entry >>> 16) + suffix];
            }
            return entry;
        }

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
            int[] table = AllocateTable(codes, book);
            Span<int> tuple = stackalloc int[4];
            for (int symbol = 0; symbol < codes.Length; symbol++)
            {
                int code = (int)(codes[symbol] >> 5);
                int signs = book?.Unpack(symbol, tuple) ?? 0;
                int length = (int)(codes[symbol] & 31) + signs;
                int dimensions = book?.Dimensions ?? 0;
                int flags = codebook == 11 && (tuple[0] == 16 || tuple[1] == 16) ? Escape : 0;
                for (int mask = 0; mask < (1 << signs); mask++)
                {
                    int payload = dimensions == 0 ? symbol << 5 : Pack(tuple[..dimensions], signs, mask);
                    int entry = flags | payload | length;
                    Fill(table, (code << signs) | mask, length, entry);
                }
            }
            return table;
        }

        // Spectral leaves store two signed bytes or four signed nibbles above the length and flags.
        private static int Pack(ReadOnlySpan<int> tuple, int signs, int mask)
        {
            int bits = 16 / tuple.Length;
            int packed = 0;
            for (int j = 0; j < tuple.Length; j++)
            {
                int value = tuple[j];
                if (signs != 0 && value != 0)
                {
                    signs--;
                    if ((mask & (1 << signs)) != 0)
                    {
                        value = -value;
                    }
                }
                packed |= (value & ((1 << bits) - 1)) << (16 + bits * j);
            }
            return packed;
        }

        private static int[] AllocateTable(ReadOnlySpan<uint> codes, AacSpectralCodebook? book)
        {
            Span<int> widths = stackalloc int[PrefixCount];
            widths.Clear();
            Span<int> tuple = stackalloc int[4];
            for (int symbol = 0; symbol < codes.Length; symbol++)
            {
                int code = (int)(codes[symbol] >> 5);
                int length = (int)(codes[symbol] & 31);
                int signs = book?.Unpack(symbol, tuple) ?? 0;
                int extra = length + signs - PrefixBits;
                if (extra > 0)
                {
                    int first = (code << signs) >> extra;
                    int last = (((code + 1) << signs) - 1) >> extra;
                    for (int i = first; i <= last; i++)
                    {
                        widths[i] = Math.Max(widths[i], extra);
                    }
                }
            }
            int size = PrefixCount;
            foreach (int width in widths)
            {
                if (width != 0)
                {
                    size += 1 << width;
                }
            }
            int[] table = new int[size];
            int offset = PrefixCount;
            for (int i = 0; i < widths.Length; i++)
            {
                int width = widths[i];
                if (width > 0)
                {
                    table[i] = (offset << 16) | Secondary | (32 - width);
                    offset += 1 << width;
                }
            }
            return table;
        }

        private static void Fill(int[] table, int code, int length, int entry)
        {
            int unused = PrefixBits - length;
            int offset = 0;
            if (unused < 0)
            {
                int branch = table[code >> -unused];
                offset = branch >>> 16;
                code &= (1 << -unused) - 1;
                unused += 32 - (branch & 31);
            }
            table.AsSpan(offset + (code << unused), 1 << unused).Fill(entry);
        }
    }
}
