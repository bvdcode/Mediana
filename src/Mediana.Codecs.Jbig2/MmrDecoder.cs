// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.IO;

namespace Mediana.Codecs.Jbig2
{
    internal static class MmrDecoder
    {
        private const int RunPrefixBits = 13;
        private const int ModePrefixBits = 7;
        private const int CodeLengthBits = 4;
        private const int CodeLengthMask = (1 << CodeLengthBits) - 1;
        private const int Horizontal = 10;
        private const int Pass = 11;
        private const int ModeOffset = 3;
        private static readonly ushort[][] Runs = BuildRuns();
        private static readonly ushort[] Modes = BuildModes();

        private static ushort[][] BuildRuns()
        {
            ushort[][] result = [new ushort[1 << RunPrefixBits], new ushort[1 << RunPrefixBits]];
            foreach (string[] row in StandardHuffman.Rows("Fax"))
            {
                int run = StandardHuffman.Number(row[0]);
                for (int color = 0; color < result.Length; color++)
                {
                    AddPrefix(result[color], RunPrefixBits, row[color + 1], run);
                }
            }

            return result;
        }

        private static ushort[] BuildModes()
        {
            ushort[] result = new ushort[1 << ModePrefixBits];
            AddPrefix(result, ModePrefixBits, "1", ModeOffset);
            AddPrefix(result, ModePrefixBits, "001", Horizontal + ModeOffset);
            AddPrefix(result, ModePrefixBits, "0001", Pass + ModeOffset);
            AddPrefix(result, ModePrefixBits, "011", 1 + ModeOffset);
            AddPrefix(result, ModePrefixBits, "010", -1 + ModeOffset);
            AddPrefix(result, ModePrefixBits, "000011", 2 + ModeOffset);
            AddPrefix(result, ModePrefixBits, "000010", -2 + ModeOffset);
            AddPrefix(result, ModePrefixBits, "0000011", 3 + ModeOffset);
            AddPrefix(result, ModePrefixBits, "0000010", -3 + ModeOffset);
            return result;
        }

        private static void AddPrefix(Span<ushort> table, int prefixBits, string code, int value)
        {
            int unused = prefixBits - code.Length;
            table.Slice(Convert.ToInt32(code, 2) << unused, 1 << unused)
                .Fill(checked((ushort)((value << CodeLengthBits) | code.Length)));
        }

        internal static Bitmap Decode(BitReader input, int width, int height, DecodeBudget budget, bool requireTerminator = false)
        {
            Bitmap? bitmap = new Bitmap(width, height, budget);
            budget.Work((long)width * height);
            budget.Allocate(((long)width + 2) * 8);
            int[]? reference = new int[checked(width + 2)];
            int[]? current = new int[reference.Length];
            int referenceCount = 2;
            reference[0] = width;
            reference[1] = width;
            for (int y = 0; y < height; y++)
            {
                budget.Cancellation.ThrowIfCancellationRequested();
                Span<byte> row = bitmap.Data.AsSpan(y * bitmap.Stride, bitmap.Stride);
                int a0 = 0, color = 0, steps = 0;
                int referenceCursor = 0, currentCount = 0;
                bool start = true;
                ReadOnlySpan<int> changes = reference.AsSpan(0, referenceCount);
                while (a0 < width)
                {
                    if (++steps > ((long)width * 4) + 100)
                    {
                        throw new InvalidDataException("JBIG2 MMR row makes no progress.");
                    }

                    int mode = ReadMode(input);
                    if (mode == Horizontal)
                    {
                        int a1 = checked(a0 + Run(input, color, width - a0));
                        int a2 = checked(a1 + Run(input, 1 - color, width - a1));
                        Paint(row, a0, a1, color, width, current, ref currentCount);
                        Paint(row, a1, a2, 1 - color, width, current, ref currentCount);
                        a0 = a2;
                    }
                    else
                    {
                        int index = Reference(changes, a0, color, start, ref referenceCursor);
                        if (mode == Pass)
                        {
                            int b2 = changes[index + 1];
                            Paint(row, a0, b2, color, width, current, ref currentCount);
                            a0 = b2;
                        }
                        else
                        {
                            int a1 = checked(changes[index] + mode);
                            if (a1 < a0 || a1 > width)
                            {
                                throw new InvalidDataException("Invalid JBIG2 MMR vertical transition.");
                            }

                            Paint(row, a0, a1, color, width, current, ref currentCount);
                            a0 = a1;
                            color ^= 1;
                        }
                    }

                    start = false;
                }

                current[currentCount++] = width;
                current[currentCount++] = width;
                referenceCount = currentCount;
                (reference, current) = (current, reference);
            }

            bool terminator = input.AvailableBits >= 24 && input.Peek(24) == 0x001001;
            if (requireTerminator && !terminator)
            {
                throw new InvalidDataException("JBIG2 MMR is missing EOFB.");
            }

            if (terminator)
            {
                input.Bits(24);
            }

            input.Align();
            return bitmap;
        }

        private static int Reference(ReadOnlySpan<int> changes, int a0, int color, bool start, ref int cursor)
        {
            while (changes[cursor] < a0 || (!start && changes[cursor] == a0))
            {
                cursor++;
            }

            return Math.Min(cursor + ((cursor ^ color) & 1), changes.Length - 2);
        }

        private static void Paint(Span<byte> row, int from, int to, int color, int width, Span<int> changes, ref int count)
        {
            if (color == 0 || from == to) { return; }

            if (count > 0 && changes[count - 1] == from) { count--; }
            else { changes[count++] = from; }
            if (to < width) { changes[count++] = to; }

            int first = from >> 3, last = (to - 1) >> 3;
            byte start = (byte)(255 >> (from & 7));
            byte end = (byte)(255 << (7 - ((to - 1) & 7)));
            if (first == last)
            {
                row[first] |= (byte)(start & end);
                return;
            }

            row[first] |= start;
            row.Slice(first + 1, last - first - 1).Fill(255);
            row[last] |= end;
        }

        private static int Run(BitReader input, int color, int maximum)
        {
            int total = 0;
            ushort[] codes = Runs[color];
            while (true)
            {
                int entry = codes[input.PeekPrefix(RunPrefixBits)];
                int run = entry >> CodeLengthBits;
                if (entry == 0)
                {
                    input.Advance(RunPrefixBits);
                    throw new InvalidDataException("Invalid JBIG2 MMR run.");
                }
                input.Advance(entry & CodeLengthMask);
                if (run > maximum - total)
                {
                    throw new InvalidDataException("Invalid JBIG2 MMR run.");
                }

                total += run;
                if (run < 64)
                {
                    return total;
                }
            }
        }

        private static int ReadMode(BitReader input)
        {
            int entry = Modes[input.PeekPrefix(ModePrefixBits)];
            if (entry == 0)
            {
                input.Advance(ModePrefixBits);
                throw new NotSupportedException("Invalid or unsupported JBIG2 MMR extension mode.");
            }

            input.Advance(entry & CodeLengthMask);
            return (entry >> CodeLengthBits) - ModeOffset;
        }
    }
}
