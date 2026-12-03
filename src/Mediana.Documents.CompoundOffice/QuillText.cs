// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using System.Text;
using static Mediana.Documents.CompoundOffice.PublisherBlocks;

namespace Mediana.Documents.CompoundOffice
{
    internal class QuillText
    {
        private static readonly Encoding Unicode = new UnicodeEncoding(false, false, true);
        private readonly Dictionary<int, (int Start, int Length)> _stories = [];
        private readonly QuillTextRange[] _paragraphs;
        private readonly QuillTextRange[] _characters;
        private readonly ReadOnlyMemory<byte>[] _defaults;
        private readonly QuillStyles _styles;
        private readonly string _text;
        private readonly WordReaderOptions _limits;
        private readonly CancellationToken _token;
        private int _blockCount;

        internal QuillText(ReadOnlyMemory<byte> stream, PublisherContents contents, WordReaderOptions limits, CancellationToken token)
        {
            _token = token;
            _limits = limits;
            if (!stream.Span.StartsWith("CHNKINK "u8)) { throw new InvalidDataException("Invalid Publisher Quill signature."); }
            QuillChunk[] chunks = ReadDirectory(stream);
            QuillChunk text = chunks.FirstOrDefault(chunk => chunk.Name == "TEXT");
            if (text.Data.Length / 2 > limits.MaximumCharacters) { throw new InvalidDataException("Publisher exceeds MaximumCharacters."); }
            _text = Unicode.GetString(text.Data.Span);
            _paragraphs = QuillStyles.Ranges(chunks.Where(chunk => chunk.Name == "FDPP"), text, limits.MaximumBlocks, token);
            _characters = QuillStyles.Ranges(chunks.Where(chunk => chunk.Name == "FDPC"), text, limits.MaximumBlocks, token);
            _defaults = QuillStyles.Defaults(chunks.Where(chunk => chunk.Name == "STSH").ElementAtOrDefault(1).Data, limits.MaximumBlocks, token);
            _styles = new(contents, Fonts(chunks.FirstOrDefault(chunk => chunk.Name == "FONT").Data),
                Colors(chunks.FirstOrDefault(chunk => chunk.Name == "PL  ").Data), token);
            if (_text.Length != 0)
            {
                ReadStories(chunks.FirstOrDefault(chunk => chunk.Name == "SYID").Data.Span,
                    chunks.FirstOrDefault(chunk => chunk.Name == "STRS").Data.Span);
            }
        }

        internal IReadOnlyList<WordBlock> ReadStory(int id)
        {
            if (!_stories.TryGetValue(id, out (int Start, int Length) range))
            { throw new InvalidDataException("Missing Publisher text frame story."); }
            List<WordBlock> blocks = [];
            int end = range.Start + range.Length;
            int position = range.Start;
            int paragraphIndex = FirstRange(_paragraphs, position);
            int characterIndex = FirstRange(_characters, position);
            while (position < end)
            {
                _token.ThrowIfCancellationRequested();
                if (++_blockCount > _limits.MaximumBlocks) { throw new InvalidDataException("Publisher exceeds MaximumBlocks."); }
                int mark = _text.AsSpan(position, end - position).IndexOfAny('\r', '\f');
                int last = mark < 0 ? end : position + mark;
                int paragraphEnd = mark < 0 ? end : last + 1;
                if (paragraphEnd < end && _text[last] == '\r' && _text[paragraphEnd] == '\n') { paragraphEnd++; }
                ReadOnlyMemory<byte> paragraph = StyleAt(_paragraphs, ref paragraphIndex, position).Style;
                (WordRunFormat run, WordParagraphFormat format) = _styles.Paragraph(_defaults, paragraph);
                List<WordInline> items = [];
                while (position < last)
                {
                    QuillTextRange character = StyleAt(_characters, ref characterIndex, position);
                    int stop = Math.Min(last, character.End);
                    WordRunFormat styled = _styles.Character(run, character.Style);
                    AddText(items, _text.AsSpan(position, stop - position), styled);
                    position = stop;
                }
                WordRunFormat ending = _styles.Character(run, StyleAt(_characters, ref characterIndex, last).Style);
                blocks.Add(new WordParagraph(items.AsReadOnly(), format, ending));
                position = paragraphEnd;
            }
            return blocks.AsReadOnly();
        }

        private static void AddText(List<WordInline> items, ReadOnlySpan<char> value, WordRunFormat format)
        {
            int start = 0;
            for (int i = 0; i < value.Length; i++)
            {
                char current = value[i];
                if (current >= ' ' && current != '\ufffc') { continue; }
                if (i > start) { items.Add(new WordText(value[start..i].ToString(), format)); }
                switch (current)
                {
                    case '\t': items.Add(new WordTab(format)); break;
                    case '\n' or '\v': items.Add(new WordBreak(false, format)); break;
                    default: throw new NotSupportedException($"Unsupported Publisher story character U+{(int)current:X4}.");
                }
                start = i + 1;
            }
            if (start < value.Length) { items.Add(new WordText(value[start..].ToString(), format)); }
        }

        private QuillChunk[] ReadDirectory(ReadOnlyMemory<byte> stream)
        {
            List<QuillChunk> chunks = [];
            HashSet<int> visited = [];
            for (int position = 0x18; position != -1;)
            {
                _token.ThrowIfCancellationRequested();
                if (!visited.Add(position)) { throw new InvalidDataException("Cycle in Publisher Quill directory."); }
                int count = U16(stream.Span, position + 2);
                if (count > _limits.Package.MaximumParts - chunks.Count)
                { throw new InvalidDataException("Publisher Quill exceeds MaximumParts."); }
                _ = Span(stream.Span, position, 8 + count * 24);
                for (int i = 0; i < count; i++)
                {
                    int p = position + 8 + i * 24;
                    if (U16(stream.Span, p) != 24) { throw new InvalidDataException("Invalid Publisher Quill chunk reference."); }
                    string name = Encoding.ASCII.GetString(Span(stream.Span, p + 2, 4));
                    int start = I32(stream.Span, p + 16), size = I32(stream.Span, p + 20);
                    _ = Span(stream.Span, start, size);
                    chunks.Add(new(name, start, stream.Slice(start, size)));
                }
                position = I32(stream.Span, position + 4);
            }
            return chunks.ToArray();
        }

        private void ReadStories(ReadOnlySpan<byte> ids, ReadOnlySpan<byte> lengths)
        {
            int count = I32(ids, 4), offset = I32(lengths, 4);
            if (count < 0 || count > _limits.MaximumBlocks || count != I32(lengths, 0) || offset < 4
                || count > (ids.Length - 8) / 4 || offset > lengths.Length - 4 || count > (lengths.Length - offset - 4) / 4)
            { throw new InvalidDataException("Invalid Publisher text story table."); }
            int position = 0;
            for (int i = 0; i < count; i++)
            {
                _token.ThrowIfCancellationRequested();
                int id = I32(ids, 8 + i * 4), length = I32(lengths, offset + 4 + i * 4);
                if (length < 0 || length > _text.Length - position || !_stories.TryAdd(id, (position, length)))
                { throw new InvalidDataException("Invalid Publisher text story range or id."); }
                position += length;
            }
            if (position != _text.Length) { throw new InvalidDataException("Publisher stories do not cover the text stream."); }
        }

        private string[] Fonts(ReadOnlyMemory<byte> chunk)
        {
            if (chunk.IsEmpty) { return []; }
            int count = I32(chunk.Span, 4);
            if (count < 0 || count > _limits.Package.MaximumParts || count > (chunk.Length - 20) / 4)
            { throw new InvalidDataException("Invalid Publisher font table."); }
            string[] fonts = new string[count];
            int offset = 20 + count * 4;
            for (int index = 0; index < count; index++)
            {
                _token.ThrowIfCancellationRequested();
                int size = U16(chunk.Span, offset) * 2;
                fonts[index] = Unicode.GetString(Span(chunk.Span, offset + 2, size)).TrimEnd('\0');
                _ = Span(chunk.Span, offset, size + 6);
                offset += size + 6;
            }
            return fonts;
        }

        private int[] Colors(ReadOnlyMemory<byte> chunk)
        {
            if (chunk.IsEmpty) { return []; }
            int count = I32(chunk.Span, 0);
            if (count < 0 || count > _limits.Package.MaximumParts || count > (chunk.Length - 12) / 4)
            { throw new InvalidDataException("Invalid Publisher text color table."); }
            int[] colors = new int[count];
            int offset = 12;
            for (int index = 0; index < count; index++)
            {
                ReadOnlyMemory<byte> data = Chunk(chunk, offset);
                colors[index] = Read(data, _token).First(block => block.Id == 1).Number;
                offset += data.Length + 4;
            }
            return colors;
        }

        private static QuillTextRange StyleAt(QuillTextRange[] ranges, ref int index, int position)
        {
            while (index < ranges.Length && ranges[index].End <= position) { index++; }
            return index < ranges.Length ? ranges[index] : new(int.MaxValue, default);
        }

        private static int FirstRange(QuillTextRange[] ranges, int position)
        {
            int low = 0, high = ranges.Length;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (ranges[middle].End <= position) { low = middle + 1; }
                else { high = middle; }
            }
            return low;
        }
    }
}
