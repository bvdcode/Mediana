// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Mp3
{
    internal static class Mp3Huffman
    {
        public static (int X, int Y) ReadPair(ref Mp3BitReader bits, int table)
        {
            if (table == 0)
            {
                return (0, 0);
            }
            ReadOnlySpan<int> lookup = Mp3HuffmanLookup.Pairs(table);
            return ReadPair(ref bits, lookup, Mp3HuffmanCodes.Linbits[table]);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static void ReadPairs(ref Mp3BitReader bits, int table, scoped Span<int> output)
        {
            if (output.IsEmpty)
            {
                return;
            }
            if (table == 0)
            {
                output.Clear();
                return;
            }
            ReadOnlySpan<int> lookup = Mp3HuffmanLookup.Pairs(table);
            int extension = Mp3HuffmanCodes.Linbits[table];
            for (int i = 0; i < output.Length; i += 2)
            {
                (output[i], output[i + 1]) = ReadPair(ref bits, lookup, extension);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static (int X, int Y) ReadPair(ref Mp3BitReader bits, ReadOnlySpan<int> lookup, int extension)
        {
            int entry = HuffmanPrefixTable.Lookup(lookup, bits.PeekWord());
            bits.Skip(entry & HuffmanPrefixTable.LengthMask);
            if ((entry & HuffmanPrefixTable.Escape) == 0)
            {
                return HuffmanPrefixTable.UnpackPair(entry);
            }
            int symbol = entry >>> 16;
            int x = ReadSignedValue(ref bits, symbol >> 4, extension);
            int y = ReadSignedValue(ref bits, symbol & 15, extension);
            return (x, y);
        }

        /// <summary>An incomplete final quadruple is stuffing. Failed reads leave the cursor and output unchanged.</summary>
        public static bool TryReadQuad(ref Mp3BitReader bits, int table, scoped Span<int> values)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(values.Length, 4);
            return TryReadQuad(ref bits, Mp3HuffmanLookup.Quads(table), values);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryReadQuad(ref Mp3BitReader bits, ReadOnlySpan<int> lookup, scoped Span<int> values)
        {
            int entry = HuffmanPrefixTable.Lookup(lookup, bits.PeekWord());
            int length = entry & HuffmanPrefixTable.LengthMask;
            if (length > bits.Remaining)
            {
                return false;
            }
            bits.Skip(length);
            HuffmanPrefixTable.UnpackQuad(entry, values);
            return true;
        }

        private static int ReadSignedValue(ref Mp3BitReader bits, int value, int extension)
        {
            if (value == 15)
            {
                value += bits.Read(extension);
            }
            return value == 0 || bits.Read(1) == 0 ? value : -value;
        }
    }
}
