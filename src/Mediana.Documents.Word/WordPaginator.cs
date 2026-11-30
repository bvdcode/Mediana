// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal class WordPaginator(int maximumPages, CancellationToken token, WordMarginLayout? margins = null)
    {
        private readonly List<WordPaginatedPage> _pages = [];
        private List<WordPaint> _page = [];
        private WordSection _section = null!;
        private WordSection _pageSection = null!;
        private bool _first;
        private double _bodyTop;
        private double _y;
        private double _after;
        private const double NoteGap = 7;
        private readonly HashSet<int> _emittedNotes = [];
        private readonly List<(IReadOnlyList<WordPaint> Paint, double Height, bool BeneathText)> _notes = [];
        private double _noteHeight;
        private WordPageGeometry Geometry => _section.Geometry;
        private double BodyHeight => Geometry.Height - _bodyTop - Geometry.Bottom;
        private double Available => BodyHeight - _noteHeight;

        internal IReadOnlyList<WordPaginatedPage> Paginate(IReadOnlyList<WordSection> sections, WordFlowBuilder flow)
        {
            foreach (WordSection section in sections)
            {
                token.ThrowIfCancellationRequested();
                BeginSection(section);
                double width = Geometry.Width - Geometry.Left - Geometry.Right;
                Add(flow.Build(section.Blocks, width), flow, width);
                if (section.Endnotes.Count != 0) { Add(flow.Build(section.Endnotes, width), flow, width); }
            }
            Append(false);
            return _pages.AsReadOnly();
        }

        private void BeginSection(WordSection section)
        {
            if (_section is null)
            {
                _section = section;
                SetPageSection(section, true);
                return;
            }
            switch (section.Start)
            {
                case WordSectionStart.Continuous:
                    if (section.Geometry != Geometry) { throw new NotSupportedException("Continuous Word sections with changed page geometry are not supported."); }
                    _section = section;
                    if (_page.Count == 0) { SetPageSection(section, true); }
                    return;
                case WordSectionStart.NextPage:
                case WordSectionStart.EvenPage:
                case WordSectionStart.OddPage:
                    if (_page.Count > 0 || _y > 0) { Next(); }
                    _section = section;
                    SetPageSection(section, true);
                    break;
                default: throw new InvalidDataException("Invalid Word section start.");
            }
            bool blank = section.Start switch
            {
                WordSectionStart.NextPage => false,
                WordSectionStart.EvenPage => (_pages.Count + 1) % 2 != 0,
                WordSectionStart.OddPage => (_pages.Count + 1) % 2 != 1,
                WordSectionStart.Continuous => throw new InvalidDataException("Unexpected continuous Word section."),
                _ => throw new InvalidDataException("Invalid Word section start.")
            };
            if (blank) { Append(true); SetPageSection(section, true); }
        }

        private void SetPageSection(WordSection section, bool first)
        {
            _pageSection = section;
            _first = first;
            _bodyTop = margins?.BodyTop(section, first, _pages.Count) ?? section.Geometry.Top;
        }

        private void Add(IReadOnlyList<WordFlowBlock> blocks, WordFlowBuilder flow, double width)
        {
            for (int index = 0; index < blocks.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                WordFlowBlock block = blocks[index];
                double spacing = Math.Max(_after, block.Before), height = block.Lines.Sum(line => line.Height);
                if (block.PageBreakBefore && _y > 0) { Next(); spacing = block.Before; }
                double keepHeight = block.KeepTogether ? height : block.Lines[0].Height;
                if (block.WidowControl && block.Lines.Count > 1) { keepHeight = Math.Max(keepHeight, block.Lines[0].Height + block.Lines[1].Height); }
                if (block.KeepNext)
                {
                    keepHeight = height;
                    for (int next = index + 1; next < blocks.Count; next++)
                    {
                        keepHeight += Math.Max(blocks[next - 1].After, blocks[next].Before);
                        keepHeight += blocks[next].KeepNext ? blocks[next].Lines.Sum(line => line.Height) : blocks[next].Lines[0].Height;
                        if (!blocks[next].KeepNext || keepHeight > BodyHeight) { break; }
                    }
                }
                if (_y > 0 && keepHeight <= BodyHeight && _y + spacing + keepHeight > Available) { Next(); spacing = 0; }
                _y += spacing;
                for (int lineIndex = 0; lineIndex < block.Lines.Count; lineIndex++)
                {
                    WordLine line = block.Lines[lineIndex];
                    if (_y > 0 && _y + line.Height > Available) { Next(); }
                    if (block.WidowControl && block.Lines.Count - lineIndex == 2 && _y > 0
                        && line.Height + block.Lines[lineIndex + 1].Height <= BodyHeight
                        && _y + line.Height + block.Lines[lineIndex + 1].Height > Available) { Next(); }
                    ReserveNotes(line, flow, width);
                    double consumed = 0;
                    do
                    {
                        token.ThrowIfCancellationRequested();
                        double chunk = Math.Min(line.Height - consumed, Available - _y);
                        if (chunk <= 0) { Next(); continue; }
                        bool split = consumed != 0 || chunk < line.Height;
                        IReadOnlyList<WordPaint> content = line.Paint;
                        if (split) { content = Array.AsReadOnly<WordPaint>([new WordGroupPaint(content, 0, -consumed)]); }
                        _page.Add(new WordGroupPaint(content, Geometry.Left, _bodyTop + _y,
                            split ? Geometry.Width - Geometry.Left - Geometry.Right : null, split ? chunk : null));
                        consumed += chunk;
                        _y += chunk;
                        if (consumed < line.Height) { Next(); }
                    } while (consumed < line.Height);
                    if (line.PageBreakAfter) { Next(); }
                }
                _after = block.After;
            }
        }

        private void ReserveNotes(WordLine line, WordFlowBuilder flow, double width)
        {
            List<(IReadOnlyList<WordPaint> Paint, double Height, bool BeneathText)>? layouts = null;
            double height = 0;
            Collect(line.Paint);
            if (layouts is null) { return; }
            if (_y > 0 && _y + line.Height + height + (_notes.Count == 0 ? NoteGap : 0) > Available) { Next(); }
            if (height + NoteGap + line.Height > BodyHeight)
            { throw new NotSupportedException("Word footnotes that split across multiple pages are not supported."); }
            if (_notes.Count == 0) { _noteHeight = NoteGap; }
            _noteHeight += height;
            _notes.AddRange(layouts);

            void Collect(IReadOnlyList<WordPaint> paint)
            {
                foreach (WordPaint item in paint)
                {
                    if (item is WordGroupPaint group) { Collect(group.Children); }
                    if (item is not WordFootnotePaint marker || !_emittedNotes.Add(marker.Note.Id)) { continue; }
                    (IReadOnlyList<WordPaint> note, double noteHeight) = WordFlowBuilder.Stack(flow.Build(marker.Note.Blocks, width));
                    layouts ??= [];
                    layouts.Add((note, noteHeight, marker.Note.BeneathText));
                    height += noteHeight;
                }
            }
        }

        private void Append(bool blank)
        {
            if (_pages.Count >= maximumPages) { throw new InvalidDataException("Word pagination exceeds MaximumPages."); }
            if (_notes.Count != 0)
            {
                double y = _bodyTop + (_notes.All(note => note.BeneathText) ? _y : Available);
                _page.Add(new WordRectanglePaint(Geometry.Left, y + 2, (Geometry.Width - Geometry.Left - Geometry.Right) / 3,
                    .5, new Mediana.Drawing.Rgba32(0, 0, 0)));
                y += NoteGap;
                foreach ((IReadOnlyList<WordPaint> paint, double height, bool _) in _notes)
                {
                    _page.Add(new WordGroupPaint(paint, Geometry.Left, y));
                    y += height;
                }
                _notes.Clear();
                _noteHeight = 0;
            }
            _pages.Add(new(_pageSection, _first, blank, _page.AsReadOnly()));
            _page = [];
        }

        private void Next()
        {
            Append(false);
            if (_pages.Count >= maximumPages) { throw new InvalidDataException("Word pagination exceeds MaximumPages."); }
            SetPageSection(_section, false);
            _y = 0;
            _after = 0;
        }
    }
}
