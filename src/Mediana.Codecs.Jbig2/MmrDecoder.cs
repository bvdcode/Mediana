// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Collections.Generic;
using System.IO;

namespace Mediana.Codecs.Jbig2
{
    internal static class MmrDecoder
    {
        private static readonly Dictionary<int, int>[] Runs = Codes();
        private static Dictionary<int, int>[] Codes()
        {
            Dictionary<int, int>[]? result = new[]
            {
                new Dictionary<int, int>(),
                new Dictionary<int, int>()
            };
            foreach (string[] row in StandardHuffman.Rows("Fax"))
            {
                for (int color = 0; color < result.Length; color++)
                {
                    string code = row[color + 1];
                    result[color].Add((1 << code.Length) | Convert.ToInt32(code, 2), StandardHuffman.Number(row[0]));
                }
            }

            return result;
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

                    int mode = Mode(input), index = Reference(changes, a0, color, start, ref referenceCursor), b1 = reference[index];
                    if (mode == 10)
                    {
                        int a1 = checked(a0 + Run(input, color, width - a0));
                        int a2 = checked(a1 + Run(input, 1 - color, width - a1));
                        Paint(row, a0, a1, color, width, current, ref currentCount);
                        Paint(row, a1, a2, 1 - color, width, current, ref currentCount);
                        a0 = a2;
                    }
                    else if (mode == 11)
                    {
                        int b2 = reference[Math.Min(index + 1, referenceCount - 1)];
                        Paint(row, a0, b2, color, width, current, ref currentCount);
                        a0 = b2;
                    }
                    else
                    {
                        int a1 = checked(b1 + mode);
                        if (a1 < a0 || a1 > width)
                        {
                            throw new InvalidDataException("Invalid JBIG2 MMR vertical transition.");
                        }

                        Paint(row, a0, a1, color, width, current, ref currentCount);
                        a0 = a1;
                        color ^= 1;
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
            Dictionary<int, int>? codes = Runs[color];
            while (true)
            {
                int code = 1, run = -1;
                for (int length = 1; length <= 13; length++)
                {
                    code = (code << 1) | input.Bit();
                    if (codes.TryGetValue(code, out run))
                    {
                        break;
                    }

                    run = -1;
                }

                if (run < 0 || run > maximum - total)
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

        private static int Mode(BitReader input)
        {
            if (input.Bit() != 0) { return 0; }
            int code = 2;
            for (int length = 2; length <= 7; length++)
            {
                code = (code << 1) | input.Bit();
                int? mode = code switch
                {
                    9 => 10,
                    10 => -1,
                    11 => 1,
                    17 => 11,
                    66 => -2,
                    67 => 2,
                    130 => -3,
                    131 => 3,
                    _ => null
                };
                if (mode.HasValue)
                {
                    return mode.Value;
                }
            }

            throw new NotSupportedException("Invalid or unsupported JBIG2 MMR extension mode.");
        }
    }
}
