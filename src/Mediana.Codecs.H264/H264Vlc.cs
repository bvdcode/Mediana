// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal class H264Vlc
    {
        private const int MaximumPrefixWidth = 9;
        internal const int LengthBits = 4;
        internal const int LengthMask = (1 << LengthBits) - 1;
        private readonly int[] branches;
        private readonly int[] prefixes;
        private readonly int prefixWidth;
        private readonly (ulong Bits, int Length)[] codes;

        public H264Vlc(string[] codes, int[]? symbols = null)
        {
            int maximumSymbol = -1;
            for (int index = 0; index < codes.Length; index++)
            {
                int symbol = symbols?[index] ?? index;
                ArgumentOutOfRangeException.ThrowIfNegative(symbol);
                maximumSymbol = Math.Max(maximumSymbol, symbol);
            }
            this.codes = new (ulong Bits, int Length)[checked(maximumSymbol + 1)];
            List<int> nodes = [0, 0];
            int longestCode = 0;
            for (int index = 0; index < codes.Length; index++)
            {
                string code = codes[index];
                int symbol = symbols?[index] ?? index;
                (ulong Bits, int Length) entry = (Convert.ToUInt64(code, 2), code.Length);
                if (this.codes[symbol].Length != 0)
                {
                    throw new ArgumentException("The H.264 VLC table contains a duplicate symbol.", nameof(symbols));
                }
                this.codes[symbol] = entry;
                longestCode = Math.Max(longestCode, code.Length);
                int node = 0;
                for (int bit = 0; bit < code.Length; bit++)
                {
                    int edge = node * 2 + code[bit] - '0';
                    if (bit == code.Length - 1)
                    {
                        if (nodes[edge] != 0)
                        {
                            throw new InvalidOperationException("The H.264 VLC table contains duplicate prefixes.");
                        }
                        nodes[edge] = -(symbols?[index] ?? index) - 1;
                    }
                    else
                    {
                        if (nodes[edge] < 0)
                        {
                            throw new InvalidOperationException("The H.264 VLC table contains overlapping prefixes.");
                        }
                        if (nodes[edge] == 0)
                        {
                            nodes[edge] = nodes.Count / 2;
                            nodes.Add(0);
                            nodes.Add(0);
                        }
                        node = nodes[edge];
                    }
                }
            }
            branches = nodes.ToArray();
            prefixWidth = Math.Min(MaximumPrefixWidth, longestCode);
            prefixes = BuildPrefixes(branches, prefixWidth);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Read(ref H264BitReader bits)
        {
            int prefix = bits.PeekVlcPrefix(prefixWidth, out int bufferedBits);
            int entry = prefixes[prefix];
            if (entry > 0)
            {
                int length = entry & LengthMask;
                if (length <= bufferedBits)
                {
                    bits.ConsumeVlcPrefix(length);
                    return entry >> LengthBits;
                }
            }
            else if (entry < 0 && bufferedBits >= prefixWidth)
            {
                bits.ConsumeVlcPrefix(prefixWidth);
                return ReadTree(ref bits, -entry);
            }
            return ReadTree(ref bits, 0);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int ReadDirect(ref H264CavlcDirectWindow window)
        {
            window.Ensure(prefixWidth);
            int entry = prefixes[(int)(window.Value >> (64 - prefixWidth))];
            if (entry <= 0)
            {
                return -1;
            }
            window.Skip(entry & LengthMask);
            return entry >> LengthBits;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ReadTree(ref H264BitReader bits, int node)
        {
            while (true)
            {
                int next = branches[node * 2 + bits.ReadBit()];
                if (next == 0)
                {
                    throw new InvalidDataException("An H.264 variable-length code is invalid.");
                }
                if (next < 0)
                {
                    return -next - 1;
                }
                node = next;
            }
        }

        private static int[] BuildPrefixes(int[] branches, int width)
        {
            int[] table = new int[1 << width];
            for (int prefix = 0; prefix < table.Length; prefix++)
            {
                int node = 0;
                for (int length = 1; length <= width; length++)
                {
                    node = branches[node * 2 + ((prefix >> (width - length)) & 1)];
                    if (node <= 0)
                    {
                        if (node < 0)
                        {
                            table[prefix] = ((-node - 1) << LengthBits) | length;
                        }
                        break;
                    }
                }
                if (node > 0)
                {
                    table[prefix] = -node;
                }
            }
            return table;
        }

        public void Write(H264BitWriter bits, int symbol)
        {
            if ((uint)symbol >= (uint)codes.Length || codes[symbol].Length == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(symbol));
            }
            (ulong Bits, int Length) code = codes[symbol];
            bits.WriteBits(code.Bits, code.Length);
        }

        internal int[] BuildPrefixTable(int width) => BuildPrefixes(branches, width);
    }
}
