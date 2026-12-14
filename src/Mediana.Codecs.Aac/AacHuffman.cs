// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Aac
{
    internal static class AacHuffman
    {
        public static int ReadScaleFactor(ref AacBitReader bits)
        {
            int entry = HuffmanPrefixTable.Lookup(AacHuffmanLookup.Get(0), bits.PeekWord());
            bits.Skip(entry & HuffmanPrefixTable.LengthMask);
            return (entry >> 5) - 60;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static void ReadSpectrum(ref AacBitReader bits, int codebook, scoped Span<int> values)
        {
            ReadOnlySpan<int> table = AacHuffmanLookup.Get(codebook);
            if (codebook <= 4)
            {
                if ((values.Length & 3) != 0)
                {
                    throw new InvalidDataException("The AAC spectral quadruple crosses a band boundary.");
                }
                for (int index = 0; index < values.Length; index += 4)
                {
                    int entry = HuffmanPrefixTable.Lookup(table, bits.PeekWord());
                    bits.Skip(entry & HuffmanPrefixTable.LengthMask);
                    HuffmanPrefixTable.UnpackQuad(entry, values[index..]);
                }
                return;
            }
            if ((values.Length & 1) != 0)
            {
                throw new InvalidDataException("The AAC spectral pair crosses a band boundary.");
            }
            for (int index = 0; index < values.Length; index += 2)
            {
                int entry = HuffmanPrefixTable.Lookup(table, bits.PeekWord());
                bits.Skip(entry & HuffmanPrefixTable.LengthMask);
                (int first, int second) = HuffmanPrefixTable.UnpackPair(entry);
                if ((entry & HuffmanPrefixTable.Escape) != 0)
                {
                    first = ReadEscape(ref bits, first);
                    second = ReadEscape(ref bits, second);
                }
                values[index] = first;
                values[index + 1] = second;
            }
        }

        private static int ReadEscape(ref AacBitReader bits, int value)
        {
            if (value is not (16 or -16))
            {
                return value;
            }
            int count = 4;
            while (bits.Read(1) != 0)
            {
                if (++count > 12)
                {
                    throw new InvalidDataException("The AAC spectral escape exceeds its allowed magnitude.");
                }
            }
            int magnitude = (1 << count) | bits.Read(count);
            return value < 0 ? -magnitude : magnitude;
        }
    }
}
