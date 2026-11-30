// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Buffers.Binary;
using System.IO;

namespace Mediana.Drawing.Fonts
{
    internal partial class CffFont
    {
        private static int[] ReadCharset(ReadOnlySpan<byte> data, int position, int count, bool cid)
        {
            int[] result = new int[count];
            if (!cid && position == 0)
            {
                if (count > 229) { throw new InvalidDataException("Invalid CFF ISOAdobe charset length."); }
                for (int i = 1; i < count; i++) { result[i] = i; }
                return result;
            }
            if (position < 3) { throw new NotSupportedException("Unsupported predefined CFF charset."); }
            int format = Byte(data, ref position);
            if (format is not (0 or 1 or 2)) { throw new InvalidDataException("Invalid CFF charset format."); }
            int glyph = 1;
            while (glyph < count)
            {
                int first = U16(data, ref position);
                int length = format switch
                {
                    0 => 1,
                    1 => Byte(data, ref position) + 1,
                    2 => U16(data, ref position) + 1,
                    _ => throw new InvalidDataException("Invalid CFF charset format.")
                };
                if (length > count - glyph || first + length > 65536) { throw new InvalidDataException("Invalid CFF charset range."); }
                for (int i = 0; i < length; i++) { result[glyph++] = first + i; }
            }
            return result;
        }

        private static byte[] ReadFontSelect(ReadOnlySpan<byte> data, int position, int glyphs, int fonts)
        {
            byte[] result = new byte[glyphs];
            int format = Byte(data, ref position);
            if (format == 0)
            {
                for (int i = 0; i < result.Length; i++) { result[i] = Valid(Byte(data, ref position)); }
                return result;
            }
            if (format != 3) { throw new NotSupportedException("Unsupported CFF FDSelect format."); }
            int ranges = U16(data, ref position);
            if (ranges == 0 || U16(data, ref position) != 0) { throw new InvalidDataException("Invalid CFF FDSelect ranges."); }
            int start = 0;
            for (int i = 0; i < ranges; i++)
            {
                byte font = Valid(Byte(data, ref position));
                int end = U16(data, ref position);
                if (end <= start || end > glyphs) { throw new InvalidDataException("Invalid CFF FDSelect range."); }
                result.AsSpan(start, end - start).Fill(font);
                start = end;
            }
            if (start != glyphs) { throw new InvalidDataException("CFF FDSelect does not cover the font."); }
            return result;

            byte Valid(int font) => font < fonts ? (byte)font : throw new InvalidDataException("Invalid CFF Font DICT index.");
        }

        private static int[] ReadEncoding(ReadOnlySpan<byte> data, int position, int[] charset)
        {
            int[] result = new int[256];
            if (position is 0 or 1)
            {
                ReadOnlySpan<ushort> map = position == 0 ? CffStandardEncoding.Standard : CffStandardEncoding.Expert;
                for (int i = 0; i < result.Length; i++) { result[i] = Math.Max(0, Array.IndexOf(charset, map[i])); }
                return result;
            }
            int format = Byte(data, ref position);
            int type = format & 127;
            if (type is not (0 or 1)) { throw new InvalidDataException("Invalid CFF encoding format."); }
            int ranges = Byte(data, ref position), glyph = 1;
            for (int i = 0; i < ranges; i++)
            {
                int first = Byte(data, ref position), length = type == 0 ? 1 : Byte(data, ref position) + 1;
                if (first + length > 256 || length > charset.Length - glyph)
                { throw new InvalidDataException("Invalid CFF encoding range."); }
                for (int code = first; code < first + length; code++)
                {
                    if (result[code] != 0) { throw new InvalidDataException("Duplicate CFF encoding code."); }
                    result[code] = glyph++;
                }
            }
            if ((format & 128) != 0)
            {
                int supplements = Byte(data, ref position);
                for (int i = 0; i < supplements; i++)
                {
                    int code = Byte(data, ref position), g = Array.IndexOf(charset, U16(data, ref position));
                    if (g < 0) { throw new InvalidDataException("Invalid CFF encoding supplement."); }
                    result[code] = g;
                }
            }
            return result;
        }

        private static int Byte(ReadOnlySpan<byte> data, ref int position)
        {
            CffData.Check(data.Length, position, 1);
            return data[position++];
        }

        private static int U16(ReadOnlySpan<byte> data, ref int position)
        {
            CffData.Check(data.Length, position, 2);
            int number = BinaryPrimitives.ReadUInt16BigEndian(data[position..]);
            position += 2;
            return number;
        }
    }
}
