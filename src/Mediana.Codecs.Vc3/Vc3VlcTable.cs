// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Vc3
{
    internal class Vc3VlcTable
    {
        internal const int SymbolMask = 511;
        private const int SymbolBits = 9;
        private readonly int prefixBits;
        private readonly ushort[] entries;

        internal Vc3VlcTable(ReadOnlySpan<ushort> codewords)
        {
            foreach (ushort word in codewords)
            {
                prefixBits = Math.Max(prefixBits, word >> SymbolBits);
            }
            entries = new ushort[1 << prefixBits];
            int position = 0;
            foreach (ushort word in codewords)
            {
                int step = 1 << (prefixBits - (word >> SymbolBits));
                entries.AsSpan(position, step).Fill(word);
                position += step;
            }
            if (position != entries.Length)
            {
                throw new InvalidOperationException("A VC-3 codeword table is incomplete.");
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Read(ref MsbBitReader bits)
        {
            int entry = entries[bits.Peek(prefixBits)];
            bits.Skip(entry >> SymbolBits);
            return entry & SymbolMask;
        }
    }
}
