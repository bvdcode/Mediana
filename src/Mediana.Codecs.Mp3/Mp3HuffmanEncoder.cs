// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Mp3
{
    internal static class Mp3HuffmanEncoder
    {
        public static int Select(ReadOnlySpan<int> values, out int selected)
        {
            Span<int> histogram = stackalloc int[256];
            Span<byte> symbols = stackalloc byte[256];
            histogram.Clear();
            int count = 0;
            int signs = 0;
            int escapes = 0;
            int maximum = 0;
            for (int index = 0; index < values.Length; index += 2)
            {
                int x = Math.Abs(values[index]);
                int y = Math.Abs(values[index + 1]);
                maximum = Math.Max(maximum, Math.Max(x, y));
                signs += (x == 0 ? 0 : 1) + (y == 0 ? 0 : 1);
                escapes += (x >= 15 ? 1 : 0) + (y >= 15 ? 1 : 0);
                int symbol = Math.Min(x, 15) * 16 + Math.Min(y, 15);
                if (histogram[symbol]++ == 0) { symbols[count++] = (byte)symbol; }
            }
            if (maximum == 0)
            {
                selected = 0;
                return 0;
            }
            int best = int.MaxValue;
            selected = -1;
            foreach (int table in Mp3HuffmanCodes.PairTables)
            {
                int extension = Mp3HuffmanCodes.Linbits[table];
                ReadOnlySpan<uint> codes = Mp3HuffmanCodes.Get(table);
                int bound = Math.Min(maximum, 15);
                if (bound * 17 >= codes.Length || maximum > 14 + (1 << extension))
                {
                    continue;
                }
                int bits = signs + escapes * extension;
                for (int index = 0; index < count; index++)
                {
                    int symbol = symbols[index];
                    bits += (int)(codes[symbol] & 31) * histogram[symbol];
                }
                if (bits < best)
                {
                    best = bits;
                    selected = table;
                }
            }
            return best;
        }

        public static void Write(ref Mp3BitWriter writer, ReadOnlySpan<int> values, int table)
        {
            if (table == 0) { return; }
            int extension = Mp3HuffmanCodes.Linbits[table];
            ReadOnlySpan<uint> codes = Mp3HuffmanCodes.Get(table);
            for (int index = 0; index < values.Length; index += 2)
            {
                int x = Math.Abs(values[index]);
                int y = Math.Abs(values[index + 1]);
                int symbol = Math.Min(x, 15) * 16 + Math.Min(y, 15);
                uint packed = codes[symbol];
                writer.Write(packed >> 5, (int)(packed & 31));
                if (x >= 15 && extension != 0) { writer.Write((uint)(x - 15), extension); }
                if (x != 0) { writer.Write(values[index] < 0 ? 1u : 0u, 1); }
                if (y >= 15 && extension != 0) { writer.Write((uint)(y - 15), extension); }
                if (y != 0) { writer.Write(values[index + 1] < 0 ? 1u : 0u, 1); }
            }
        }
    }
}
