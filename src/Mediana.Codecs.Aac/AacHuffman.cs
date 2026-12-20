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
            ulong window = bits.PeekWindow();
            int consumed = 0;
            if (codebook <= 4)
            {
                if ((values.Length & 3) != 0)
                {
                    throw new InvalidDataException("The AAC spectral quadruple crosses a band boundary.");
                }
                for (int index = 0; index < values.Length; index += 4)
                {
                    int entry = ReadTuple(ref bits, table, ref window, ref consumed);
                    HuffmanPrefixTable.UnpackQuad(entry, values[index..]);
                }
                bits.Skip(consumed);
                return;
            }
            if ((values.Length & 1) != 0)
            {
                throw new InvalidDataException("The AAC spectral pair crosses a band boundary.");
            }
            for (int index = 0; index < values.Length; index += 2)
            {
                int entry = ReadTuple(ref bits, table, ref window, ref consumed);
                (int first, int second) = HuffmanPrefixTable.UnpackPair(entry);
                if ((entry & HuffmanPrefixTable.Escape) != 0)
                {
                    bits.Skip(consumed);
                    first = ReadEscape(ref bits, first);
                    second = ReadEscape(ref bits, second);
                    window = bits.PeekWindow();
                    consumed = 0;
                }
                values[index] = first;
                values[index + 1] = second;
            }
            bits.Skip(consumed);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ReadTuple(ref AacBitReader bits, ReadOnlySpan<int> table, ref ulong window, ref int consumed)
        {
            // The 57-bit window must retain the same 25 high bits as PeekWord.
            if (consumed > 32)
            {
                bits.Skip(consumed);
                window = bits.PeekWindow();
                consumed = 0;
            }
            int entry = HuffmanPrefixTable.Lookup(table, (uint)(window >> 32));
            int length = entry & HuffmanPrefixTable.LengthMask;
            consumed += length;
            window <<= length;
            return entry;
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
