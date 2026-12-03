// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using static Mediana.Documents.CompoundOffice.PublisherBlocks;

namespace Mediana.Documents.CompoundOffice
{
    internal class QuillStyles(PublisherContents contents, string[] fonts, int[] colors, CancellationToken token)
    {
        internal static QuillTextRange[] Ranges(IEnumerable<QuillChunk> chunks, QuillChunk text, int maximum, CancellationToken token)
        {
            List<QuillTextRange> result = [];
            int previous = 0;
            foreach (QuillChunk chunk in chunks)
            {
                int count = U16(chunk.Data.Span, 0);
                if (count > maximum - result.Count) { throw new InvalidDataException("Publisher formatting exceeds MaximumBlocks."); }
                _ = Span(chunk.Data.Span, 8, count * 6);
                for (int index = 0; index < count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    long offset = (long)I32(chunk.Data.Span, 8 + 4 * index) - text.Offset;
                    if (offset <= 0 || offset > text.Data.Length || (offset & 1) != 0 || offset / 2 < previous)
                    { throw new InvalidDataException("Unordered Publisher run boundaries."); }
                    int address = U16(chunk.Data.Span, 8 + count * 4 + index * 2);
                    ReadOnlyMemory<byte> style = Chunk(chunk.Data, address);
                    previous = (int)offset / 2;
                    result.Add(new(previous, style));
                }
            }
            return result.ToArray();
        }

        internal static ReadOnlyMemory<byte>[] Defaults(ReadOnlyMemory<byte> data, int maximum, CancellationToken token)
        {
            if (data.IsEmpty) { return []; }
            int count = I32(data.Span, 4);
            if (count < 0 || count > maximum || count > (data.Length - 20) / 4 || count % 2 != 0)
            { throw new InvalidDataException("Invalid Publisher paragraph style list."); }
            ReadOnlyMemory<byte>[] styles = new ReadOnlyMemory<byte>[count];
            for (int i = 0; i < styles.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                int offset = I32(data.Span, 20 + i * 4);
                if (offset < count * 4 || offset > data.Length - 26) { throw new InvalidDataException("Invalid Publisher style offset."); }
                styles[i] = Chunk(data, offset + 22);
            }
            return styles;
        }

        internal (WordRunFormat Run, WordParagraphFormat Paragraph) Paragraph(ReadOnlyMemory<byte>[] defaults, ReadOnlyMemory<byte> direct)
        {
            WordRunFormat run = new();
            WordParagraphFormat paragraph = new();
            int index = Read(direct, token).FirstOrDefault(block => block.Id == 0x19).Number;
            if (defaults.Length != 0)
            {
                if (index < 0 || index >= defaults.Length / 2) { throw new InvalidDataException("Invalid Publisher paragraph style index."); }
                run = Character(run, defaults[index * 2]);
                paragraph = ParagraphFormat(paragraph, defaults[index * 2 + 1]);
            }
            return (run, ParagraphFormat(paragraph, direct));
        }

        internal WordRunFormat Character(WordRunFormat run, ReadOnlyMemory<byte> data)
        {
            foreach (PublisherBlock block in Read(data, token))
            {
                run = block.Id switch
                {
                    0x02 => run with { Bold = true },
                    0x03 => run with { Italic = true },
                    0x0c => run with { Size = WordFormatReader.Positive(Points(block.Number)) },
                    0x13 => run with { SmallCaps = true },
                    0x1e => run with { Underline = block.Number != 0 },
                    0x24 => run with { Family = Font(block.Data) },
                    0x2e => run with { Color = Color(block.Number) },
                    0x44 => run with { Color = Color(Read(block.Data, token).First(field => field.Id == 0).Number) },
                    _ => run
                };
            }
            return run;
        }

        private WordParagraphFormat ParagraphFormat(WordParagraphFormat format, ReadOnlyMemory<byte> data)
        {
            foreach (PublisherBlock block in Read(data, token))
            {
                format = block.Id switch
                {
                    0x04 => format with { Alignment = Alignment(block.Number) },
                    0x0c => format with { FirstLine = Points(block.Number) },
                    0x0d => format with { Left = Points(block.Number) },
                    0x0e => format with { Right = Points(block.Number) },
                    0x12 => format with { Before = Points(block.Number) },
                    0x13 => format with { After = Points(block.Number) },
                    0x34 => Line(format, block.Number),
                    0x57 => throw new NotSupportedException("Publisher paragraph lists are not supported."),
                    _ => format
                };
            }
            return format;
        }

        private string Font(ReadOnlyMemory<byte> properties)
        {
            PublisherBlock entry = Read(properties, token).FirstOrDefault(field => field.Type == 0x88);
            int index = Read(entry.Data, token).FirstOrDefault().Number;
            return (uint)index < fonts.Length && fonts[index].Length != 0 ? fonts[index]
                : throw new InvalidDataException("Invalid Publisher font index.");
        }

        private Drawing.Rgba32 Color(int index) => (uint)index < colors.Length
            ? contents.Color(colors[index]) : throw new InvalidDataException("Invalid Publisher text color index.");

        private static WordAlignment Alignment(int value) => value switch
        {
            0 => WordAlignment.Left,
            1 => WordAlignment.Right,
            2 => WordAlignment.Center,
            6 => WordAlignment.Justify,
            _ => throw new NotSupportedException("Unsupported Publisher paragraph alignment.")
        };

        private static WordParagraphFormat Line(WordParagraphFormat format, int spacing)
        {
            if ((spacing & 1) != 0) { return format with { LineRule = WordLineRule.Exact, Line = Points(spacing - 1) / 8 }; }
            if ((spacing & 2) != 0) { return format with { LineRule = WordLineRule.Multiple, Line = (spacing - 2) / 1_219_200d }; }
            throw new NotSupportedException("Unsupported Publisher line spacing.");
        }
    }
}
