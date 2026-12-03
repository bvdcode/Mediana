// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Word
{
    internal class BinaryWordStyles
    {
        private const int NoStyle = 4095;
        private readonly IReadOnlyList<string> _fonts;
        private readonly BinaryWordStyle?[] _styles;
        private readonly (WordParagraphFormat Paragraph, WordRunFormat Run)?[] _resolved;
        private readonly WordRunFormat _default;

        internal BinaryWordStyles(BinaryWordData data, CancellationToken token)
        {
            _fonts = Fonts(data.Table(15).Span, token);
            ReadOnlyMemory<byte> table = data.Table(1);
            ReadOnlySpan<byte> bytes = table.Span;
            int header = BinaryWordData.U16(bytes, 0);
            ReadOnlySpan<byte> info = BinaryWordData.Slice(bytes, 2, header);
            int count = BinaryWordData.U16(info, 0), baseSize = BinaryWordData.U16(info, 2);
            if (count > NoStyle || baseSize < 10) { throw new InvalidDataException("Invalid binary Word stylesheet header."); }
            _default = new() { Family = Font(BinaryWordData.U16(info, 12)), Size = 10 };
            _styles = new BinaryWordStyle?[count];
            _resolved = new (WordParagraphFormat, WordRunFormat)?[count];
            int position = 2 + header;
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                int length = BinaryWordData.U16(bytes, position);
                position += 2;
                ReadOnlySpan<byte> style = BinaryWordData.Slice(bytes, position, length);
                int start = position;
                position += length;
                if (style.IsEmpty) { continue; }
                int kindAndParent = BinaryWordData.U16(style, 2);
                int kind = kindAndParent & 15, parent = kindAndParent >> 4;
                if (kind is not (1 or 2)) { continue; }
                int cursor = checked(baseSize + 4 + BinaryWordData.U16(style, baseSize) * 2);
                int upxCount = BinaryWordData.U16(style, 4) & 15;
                ReadOnlyMemory<byte> paragraph = default, character = default;
                if (kind == 1 && upxCount > 0)
                {
                    ReadOnlyMemory<byte> upx = UpX();
                    if (upx.Length < 2) { throw new InvalidDataException("Invalid binary Word paragraph style."); }
                    paragraph = upx[2..];
                }
                if (kind == 1 && upxCount >= 2 || kind == 2 && upxCount >= 1)
                { character = UpX(); }
                _styles[i] = new(parent, paragraph, character);

                ReadOnlyMemory<byte> UpX()
                {
                    int size = BinaryWordData.U16(table.Span.Slice(start, length), cursor);
                    cursor += 2;
                    _ = BinaryWordData.Slice(table.Span.Slice(start, length), cursor, size);
                    ReadOnlyMemory<byte> result = table.Slice(start + cursor, size);
                    cursor += (size + 1) & ~1;
                    return result;
                }
            }
        }

        internal (WordParagraphFormat Paragraph, WordRunFormat Run) Resolve(int index, int depth = 0)
        {
            if (index == NoStyle) { return (new(), _default); }
            if ((uint)index >= (uint)_styles.Length || _styles[index] is not BinaryWordStyle style || depth >= _styles.Length)
            { throw new InvalidDataException("Invalid or cyclic binary Word style reference."); }
            if (_resolved[index] is { } cached) { return cached; }
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            (WordParagraphFormat paragraph, WordRunFormat run) = Resolve(style.Parent, depth + 1);
            (WordParagraphFormat, WordRunFormat) result = (Paragraph(paragraph, style.Paragraph.Span), Character(run, style.Character.Span));
            _resolved[index] = result;
            return result;
        }

        internal WordRunFormat Character(WordRunFormat format, ReadOnlySpan<byte> properties)
        {
            BinaryWordModifier sprm = new(properties);
            while (sprm.MoveNext())
            {
                switch (sprm.Code)
                {
                    case 0x0835: format = format with { Bold = sprm.Toggle(format.Bold) }; break;
                    case 0x0836: format = format with { Italic = sprm.Toggle(format.Italic) }; break;
                    case 0x0837: format = format with { Strike = sprm.Toggle(format.Strike) }; break;
                    case 0x083a: format = format with { SmallCaps = sprm.Toggle(format.SmallCaps) }; break;
                    case 0x083c: format = format with { Hidden = sprm.Toggle(format.Hidden) }; break;
                    case 0x2a3e: format = format with { Underline = sprm.Byte != 0 }; break;
                    case 0x2a42: format = format with { Color = IndexedColor(sprm.Byte) }; break;
                    case 0x4a43: format = format with { Size = WordFormatReader.Positive(sprm.Unsigned / 2d) }; break;
                    case 0x4a4f: format = format with { Family = Font(sprm.Unsigned) }; break;
                    case 0x6870:
                        if (sprm.Value[3] != 255)
                        { format = format with { Color = new(sprm.Value[0], sprm.Value[1], sprm.Value[2]) }; }
                        break;
                    case 0x2a48:
                        format = format with
                        {
                            Baseline = sprm.Byte switch
                            {
                                0 => 0,
                                1 => .33,
                                2 => -.2,
                                _ => throw new InvalidDataException("Invalid binary Word baseline mode.")
                            }
                        };
                        break;
                }
            }
            return format;
        }

        internal static WordParagraphFormat Paragraph(WordParagraphFormat format, ReadOnlySpan<byte> properties)
        {
            BinaryWordModifier sprm = new(properties);
            while (sprm.MoveNext())
            {
                switch (sprm.Code)
                {
                    case 0x2403 or 0x2461:
                        format = format with { Alignment = Alignment(sprm.Byte) };
                        break;
                    case 0x2405: format = format with { KeepLines = sprm.Byte != 0 }; break;
                    case 0x2406: format = format with { KeepNext = sprm.Byte != 0 }; break;
                    case 0x2407: format = format with { PageBreakBefore = sprm.Byte != 0 }; break;
                    case 0x2431: format = format with { WidowControl = sprm.Byte != 0 }; break;
                    case 0x840e or 0x845d: format = format with { Right = sprm.Signed / 20d }; break;
                    case 0x840f or 0x845e: format = format with { Left = sprm.Signed / 20d }; break;
                    case 0x8411 or 0x8460: format = format with { FirstLine = sprm.Signed / 20d }; break;
                    case 0xc60d or 0xc615:
                        format = format with { Tabs = BinaryWordTabs.Apply(format.Tabs, sprm.Value, sprm.Code == 0xc615) };
                        break;
                    case 0xa413: format = format with { Before = sprm.Unsigned / 20d }; break;
                    case 0xa414: format = format with { After = sprm.Unsigned / 20d }; break;
                    case 0x6412 when sprm.Signed != 0:
                        int multiple = BinaryWordData.I16(sprm.Value, 2);
                        WordLineRule rule = multiple == 1 ? WordLineRule.Multiple : sprm.Signed < 0 ? WordLineRule.Exact : WordLineRule.AtLeast;
                        double line = Math.Abs((int)sprm.Signed) / (multiple == 1 ? 240d : 20d);
                        format = format with { LineRule = rule, Line = line };
                        break;
                }
            }
            return format;
        }

        private string Font(int index) => index >= 0 && index < _fonts.Count ? _fonts[index]
            : throw new InvalidDataException("Invalid binary Word font index.");

        private static IReadOnlyList<string> Fonts(ReadOnlySpan<byte> table, CancellationToken token)
        {
            int count = BinaryWordData.U16(table, 0), position = 4;
            if (BinaryWordData.U16(table, 2) != 0 || count == 0 || count > table.Length / 40)
            { throw new InvalidDataException("Invalid binary Word font table."); }
            string[] result = new string[count];
            for (int i = 0; i < result.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                int size = BinaryWordData.Slice(table, position, 1)[0] + 1;
                ReadOnlySpan<byte> font = BinaryWordData.Slice(table, position, size);
                string names = BinaryWordText.DecodeUnicode(BinaryWordData.Slice(font, 40, size - 40));
                int end = names.IndexOf('\0');
                if (end <= 0) { throw new InvalidDataException("Binary Word font family is missing."); }
                result[i] = names[..end];
                position += size;
            }
            return result;
        }

        internal static WordAlignment Alignment(int code) => code switch
        {
            0 => WordAlignment.Left,
            1 => WordAlignment.Center,
            2 => WordAlignment.Right,
            3 => WordAlignment.Justify,
            _ => throw new NotSupportedException("Unsupported binary Word paragraph alignment.")
        };

        internal static Rgba32 IndexedColor(int index)
        {
            ReadOnlySpan<uint> colors = [0, 0, 0x0000ff, 0x00ffff, 0x00ff00, 0xff00ff, 0xff0000, 0xffff00, 0xffffff,
                0x000080, 0x008080, 0x008000, 0x800080, 0x800000, 0x808000, 0x808080, 0xc0c0c0];
            if ((uint)index >= colors.Length) { throw new InvalidDataException("Invalid binary Word indexed text color."); }
            uint color = colors[index];
            return new((byte)(color >> 16), (byte)(color >> 8), (byte)color);
        }
    }
}
