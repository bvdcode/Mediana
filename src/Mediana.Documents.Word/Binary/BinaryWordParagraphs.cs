// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal class BinaryWordParagraphs(BinaryWordData data, BinaryWordText text, BinaryWordPictures pictures, BinaryWordDrawings drawings, WordReaderOptions options, CancellationToken token)
    {
        private readonly BinaryWordFormatIndex _paragraphs = new(data, true, token);
        private readonly BinaryWordFormatIndex _characters = new(data, false, token);
        private readonly BinaryWordStyles _styles = new(data, token);
        private readonly BinaryWordLists _lists = new(data, token);
        private readonly Stack<(bool Visible, int Instruction, bool ShapeResult)> _fields = new();
        private HashSet<int>? _commentAnchors;
        private int _paragraphCount;

        internal IReadOnlyList<WordBlock> Read(int start, int limit)
        {
            List<WordBlock> paragraphs = [];
            BinaryWordTables tables = new(paragraphs);
            while (start < limit)
            {
                token.ThrowIfCancellationRequested();
                if (++_paragraphCount > options.MaximumBlocks) { throw new InvalidDataException("Binary Word exceeds MaximumBlocks."); }
                int mark = text.Text.AsSpan(start, limit - start).IndexOfAny('\r', '\a');
                int end = mark < 0 ? limit : start + mark;
                int paragraphMark = Math.Min(end, limit - 1);
                BinaryWordPiece piece = text.Piece(paragraphMark);
                BinaryWordFormatRun papx = _paragraphs.Find(FilePosition(piece, paragraphMark));
                int style = papx.Properties.Length == 0 ? 0 : BinaryWordData.U16(papx.Properties.Span, 0);
                ReadOnlySpan<byte> properties = papx.Properties.Span[Math.Min(2, papx.Properties.Length)..];
                short list = 0;
                int level = 0;
                ReadList(properties, ref list, ref level);
                ReadList(piece.Properties.Span, ref list, ref level);
                (WordParagraphFormat format, WordRunFormat run) = _styles.Resolve(style);
                WordRunFormat markFormat = Format(piece, paragraphMark, run);
                List<WordInline> inlines = [];
                BinaryWordListLevel? rule = _lists.AddPrefix(inlines, list, level, markFormat, _styles);
                if (rule is not null && list > 0) { format = BinaryWordStyles.Paragraph(format, rule.Paragraph.Span); }
                format = BinaryWordStyles.Paragraph(BinaryWordStyles.Paragraph(format, properties), piece.Properties.Span);
                Inlines(inlines, start, end, limit, run);
                WordParagraph paragraph = new(inlines.AsReadOnly(), format, markFormat);
                tables.Add(paragraph, end < limit ? text.Text[end] : '\0', properties);
                start = end + 1;
            }
            if (_fields.Count != 0) { throw new InvalidDataException("Unterminated binary Word field."); }
            tables.Finish();
            return paragraphs.AsReadOnly();
        }

        private void Inlines(List<WordInline> items, int start, int end, int sectionEnd, WordRunFormat defaults)
        {
            for (int cp = start; cp < end;)
            {
                token.ThrowIfCancellationRequested();
                BinaryWordPiece piece = text.Piece(cp);
                int fc = FilePosition(piece, cp);
                BinaryWordFormatRun span = _characters.Find(fc);
                int length = Math.Min(Math.Min(end, piece.End) - cp, Math.Max(1, (span.End - fc) / piece.BytesPerCharacter));
                WordRunFormat format = _styles.Character(_styles.Character(defaults, span.Properties.Span), piece.Properties.Span);
                int stop = cp + length;
                int textStart = cp;
                while (cp < stop)
                {
                    char value = text.Text[cp++];
                    if (value >= ' ') { continue; }
                    if (Visible() && cp - 1 > textStart)
                    { items.Add(new WordText(text.Text[textStart..(cp - 1)], format)); }
                    switch (value)
                    {
                        case '\x01':
                            if (Visible())
                            {
                                WordInline picture = pictures.Read(span.Properties.Span, piece.Properties.Span, format);
                                items.Add(DrawingFieldPreview(cp - 1) ? ShapeFieldExtent(picture) : picture);
                            }
                            break;
                        case '\x05':
                            if (Visible()) { RequireCommentAnchor(cp - 1); }
                            break;
                        case '\x08':
                            if (Visible()) { items.Add(drawings.At(cp - 1, format)); }
                            break;
                        case '\t': if (Visible()) { items.Add(new WordTab(format)); } break;
                        case '\v': if (Visible()) { items.Add(new WordBreak(false, format)); } break;
                        case '\f': if (Visible() && cp < sectionEnd) { items.Add(new WordBreak(true, format)); } break;
                        case '\x13': _fields.Push((false, cp, false)); break;
                        case '\x14':
                            if (!_fields.TryPop(out (bool Visible, int Instruction, bool ShapeResult) field) || field.ShapeResult)
                            { throw new InvalidDataException("Unexpected binary Word field separator."); }
                            _fields.Push((Visible(), field.Instruction, ShapeField(text.Text.AsSpan(field.Instruction, cp - field.Instruction - 1))));
                            break;
                        case '\x15':
                            if (!_fields.TryPop(out _)) { throw new InvalidDataException("Unexpected binary Word field end."); }
                            break;
                        case '\x1e': if (Visible()) { items.Add(new WordText("\u2011", format)); } break;
                        case '\x1f': if (Visible()) { items.Add(new WordText("\u00ad", format)); } break;
                        case '\0': break;
                        default:
                            if (Visible()) { throw new NotSupportedException($"Unsupported binary Word control character U+{(int)value:X4}."); }
                            break;
                    }
                    textStart = cp;
                }
                if (Visible() && cp > textStart) { items.Add(new WordText(text.Text[textStart..cp], format)); }
            }
        }

        private void RequireCommentAnchor(int position)
        {
            _commentAnchors ??= ReadCommentAnchors();
            if (!_commentAnchors.Contains(position)) { throw new InvalidDataException("Binary Word comment reference has no annotation."); }
        }

        private HashSet<int> ReadCommentAnchors()
        {
            const int positionSize = 4, annotationSize = 30;
            ReadOnlySpan<byte> entries = data.Table(4).Span;
            if (entries.Length < positionSize || (entries.Length - positionSize) % (positionSize + annotationSize) != 0)
            { throw new InvalidDataException("Invalid binary Word comment reference table."); }
            int count = (entries.Length - positionSize) / (positionSize + annotationSize);
            if (count > options.MaximumBlocks) { throw new InvalidDataException("Binary Word comments exceed MaximumBlocks."); }
            HashSet<int> anchors = [];
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                int anchor = BinaryWordData.I32(entries, i * positionSize);
                if ((uint)anchor >= data.MainCharacters || text.Text[anchor] != '\x05' || !anchors.Add(anchor))
                { throw new InvalidDataException("Invalid binary Word comment position."); }
            }
            return anchors;
        }

        private bool Visible() => _fields.Count == 0 || _fields.Peek().Visible;

        private bool DrawingFieldPreview(int cp) => cp >= 2 && text.Text[cp - 1] == '\x08' && text.Text[cp - 2] == '\x14'
            && _fields.TryPeek(out (bool Visible, int Instruction, bool ShapeResult) field) && field.ShapeResult;

        private static WordDrawing ShapeFieldExtent(WordInline picture) => picture switch
        {
            WordDrawing drawing => drawing with { Paint = [] },
            WordPicture image => new(image.Width, image.Height, [], image.Format),
            _ => throw new InvalidDataException("Invalid binary Word SHAPE field picture.")
        };

        private static bool ShapeField(ReadOnlySpan<char> code)
        {
            code = code.TrimStart();
            return code.StartsWith("SHAPE", StringComparison.OrdinalIgnoreCase)
                && (code.Length == 5 || char.IsWhiteSpace(code[5]));
        }

        private WordRunFormat Format(BinaryWordPiece piece, int cp, WordRunFormat defaults) =>
            _styles.Character(_styles.Character(defaults, _characters.Find(FilePosition(piece, cp)).Properties.Span), piece.Properties.Span);

        private static int FilePosition(BinaryWordPiece piece, int cp) => checked(piece.FileOffset + (cp - piece.Start) * piece.BytesPerCharacter);

        private static void ReadList(ReadOnlySpan<byte> properties, ref short list, ref int level)
        {
            BinaryWordModifier sprm = new(properties);
            while (sprm.MoveNext())
            {
                switch (sprm.Code)
                {
                    case 0x460b: list = (short)sprm.Signed; break;
                    case 0x260a: level = sprm.Byte; break;
                }
            }
        }
    }
}
