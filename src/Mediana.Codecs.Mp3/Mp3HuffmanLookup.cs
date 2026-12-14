// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Mp3
{
    internal static class Mp3HuffmanLookup
    {
        private static readonly int[][] tables = Mp3HuffmanCodes.MapTrees(Build);

        public static ReadOnlySpan<int> Pairs(int table)
        {
            if ((uint)table >= 32 || tables[table] is null)
            {
                throw new InvalidDataException("The MP3 pair codebook is reserved or invalid.");
            }
            return tables[table];
        }

        public static ReadOnlySpan<int> Quads(int table) => table switch
        {
            0 => tables[32],
            1 => tables[33],
            _ => throw new InvalidDataException("The MP3 quadruple codebook is invalid.")
        };

        private static int[] Build(int table)
        {
            bool quad = table >= 32;
            bool extended = table is >= 16 and < 32;
            ReadOnlySpan<uint> codes = Mp3HuffmanCodes.Get(table);
            Span<byte> signs = stackalloc byte[codes.Length];
            for (int symbol = 0; symbol < codes.Length; symbol++)
            {
                if (quad)
                {
                    signs[symbol] = (byte)BitOperations.PopCount((uint)symbol);
                }
                else
                {
                    int x = symbol >> 4;
                    int y = symbol & 15;
                    // Linbits precede the sign of each escaped value and can exceed the prefix word.
                    signs[symbol] = extended && (x == 15 || y == 15) ? (byte)0 : (byte)((x == 0 ? 0 : 1) + (y == 0 ? 0 : 1));
                }
            }
            Span<int> tuple = stackalloc int[quad ? 4 : 2];
            int[] lookup = HuffmanPrefixTable.Allocate(codes, signs);
            for (int symbol = 0; symbol < codes.Length; symbol++)
            {
                uint packed = codes[symbol];
                if (packed == 0)
                {
                    continue;
                }
                int suffix = signs[symbol];
                int code = (int)(packed >> 5) << suffix;
                int length = (int)(packed & HuffmanPrefixTable.LengthMask) + suffix;
                if (suffix == 0 && symbol != 0)
                {
                    HuffmanPrefixTable.Fill(lookup, code, length, HuffmanPrefixTable.Escape | (symbol << 16));
                    continue;
                }
                if (quad)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        tuple[i] = (symbol >> (3 - i)) & 1;
                    }
                }
                else
                {
                    tuple[0] = symbol >> 4;
                    tuple[1] = symbol & 15;
                }
                for (int mask = 0; mask < 1 << suffix; mask++)
                {
                    int values = HuffmanPrefixTable.PackSigned(tuple, suffix, mask);
                    HuffmanPrefixTable.Fill(lookup, code | mask, length, values);
                }
            }
            return lookup;
        }
    }
}
