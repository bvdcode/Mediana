// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Entropy
{
    /// <summary>Two-level MSB-first lookup for complete static codebooks with optional sign suffixes.</summary>
    internal static class HuffmanPrefixTable
    {
        private const int PrefixBits = 9;
        private const int PrefixCount = 1 << PrefixBits;
        private const int Secondary = 1 << 15;
        public const int Escape = 1 << 14;
        public const int LengthMask = 31;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static (int X, int Y) UnpackPair(int entry) => (entry << 8 >> 24, entry >> 24);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void UnpackQuad(int entry, Span<int> values)
        {
            values[0] = entry << 12 >> 28;
            values[1] = entry << 8 >> 28;
            values[2] = entry << 4 >> 28;
            values[3] = entry >> 28;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Lookup(ReadOnlySpan<int> table, uint word)
        {
            int entry = table[(int)(word >> (32 - PrefixBits))];
            if ((entry & Secondary) != 0)
            {
                int suffix = (int)((word << PrefixBits) >> (entry & LengthMask));
                entry = table[(entry >>> 16) + suffix];
            }
            return entry;
        }

        public static int[] Allocate(ReadOnlySpan<uint> codes, ReadOnlySpan<byte> signs)
        {
            Span<int> widths = stackalloc int[PrefixCount];
            widths.Clear();
            for (int symbol = 0; symbol < codes.Length; symbol++)
            {
                int code = (int)(codes[symbol] >> 5);
                int length = (int)(codes[symbol] & LengthMask);
                int suffix = signs[symbol];
                int extra = length + suffix - PrefixBits;
                if (extra > 0)
                {
                    int first = (code << suffix) >> extra;
                    int last = (((code + 1) << suffix) - 1) >> extra;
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
                    table[i] = (checked((ushort)offset) << 16) | Secondary | (32 - width);
                    offset += 1 << width;
                }
            }
            return table;
        }

        // Spectral leaves store two signed bytes or four signed nibbles above the length and flags.
        public static int PackSigned(ReadOnlySpan<int> tuple, int signs, int mask)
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

        // Bit 15 distinguishes second-level offsets. Leaves store the bit count in the low five bits.
        public static void Fill(Span<int> table, int code, int length, int payload)
        {
            int unused = PrefixBits - length;
            int offset = 0;
            if (unused < 0)
            {
                int branch = table[code >> -unused];
                offset = branch >>> 16;
                code &= (1 << -unused) - 1;
                unused += 32 - (branch & LengthMask);
            }
            table.Slice(offset + (code << unused), 1 << unused).Fill(payload | length);
        }
    }
}
