// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Aac
{
    internal static class AacHuffmanEncoder
    {
        public static int CountSymbol(int codebook, int symbol) => (int)(AacHuffmanCodes.Get(codebook)[symbol] & 31);

        public static (byte Book, int Bits) SelectCodebook(ReadOnlySpan<int> values) =>
            AacSpectralCosts.Select(values);

        public static void WriteSymbol(ref AacBitWriter bits, int codebook, int symbol)
        {
            uint packed = AacHuffmanCodes.Get(codebook)[symbol];
            bits.Write(packed >> 5, (int)(packed & 31));
        }

        public static int Count(int codebook, ReadOnlySpan<int> values)
        {
            AacSpectralCodebook book = AacSpectralCodebook.Get(codebook);
            int total = 0;
            for (int start = 0; start < values.Length; start += book.Dimensions)
            {
                ReadOnlySpan<int> tuple = values.Slice(start, book.Dimensions);
                int symbol = book.Symbol(tuple);
                if (symbol < 0)
                {
                    return int.MaxValue;
                }
                total += (int)(AacHuffmanCodes.Get(codebook)[symbol] & 31);
                for (int index = 0; index < tuple.Length; index++)
                {
                    int magnitude = Math.Abs(tuple[index]);
                    if (!book.Signed && magnitude != 0)
                    {
                        total++;
                    }
                    if (codebook == 11 && magnitude >= 16)
                    {
                        total += 2 * BitOperations.Log2((uint)magnitude) - 3;
                    }
                }
            }
            return total;
        }

        public static void Write(ref AacBitWriter bits, int codebook, ReadOnlySpan<int> values)
        {
            AacSpectralCodebook book = AacSpectralCodebook.Get(codebook);
            for (int start = 0; start < values.Length; start += book.Dimensions)
            {
                ReadOnlySpan<int> tuple = values.Slice(start, book.Dimensions);
                int symbol = book.Symbol(tuple);
                if (symbol < 0)
                {
                    throw new InvalidOperationException("The spectral tuple cannot be represented by its AAC codebook.");
                }
                WriteSymbol(ref bits, codebook, symbol);
                if (!book.Signed)
                {
                    foreach (int value in tuple)
                    {
                        if (value != 0)
                        {
                            bits.Write(value < 0 ? 1u : 0, 1);
                        }
                    }
                }
                if (codebook == 11)
                {
                    foreach (int value in tuple)
                    {
                        int magnitude = Math.Abs(value);
                        if (magnitude >= 16)
                        {
                            int count = BitOperations.Log2((uint)magnitude);
                            bits.Write((1u << (count - 4)) - 1, count - 4);
                            bits.Write(0, 1);
                            bits.Write((uint)(magnitude - (1 << count)), count);
                        }
                    }
                }
            }
        }
    }
}
