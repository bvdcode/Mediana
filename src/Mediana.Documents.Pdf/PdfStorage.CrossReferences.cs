// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfStorage
    {
        private PdfValue ReadSection(int offset, CancellationToken token, bool hybrid = false)
        {
            BeginSection(offset);
            PdfSyntax syntax = Syntax(offset, token);
            int start = syntax.Position;
            PdfCrossReferenceSection section;
            bool table = syntax.Word() == "xref";
            if (table) { section = ReadTable(syntax, token); }
            else
            {
                syntax.Position = start;
                section = ReadXrefStream(ReadIndirect(syntax, null, token), token);
            }
            ApplySection(section, hybrid);
            PdfValue trailer = section.Trailer;
            if (table && trailer.Get("XRefStm").Kind != PdfValueKind.Null) { ReadSection(trailer.Get("XRefStm").Integer(), token, hybrid: true); }
            if (trailer.Get("Prev").Kind != PdfValueKind.Null) { ReadSection(trailer.Get("Prev").Integer(), token); }
            return trailer;
        }

        private void BeginSection(int offset)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (_sections.Count >= Budget.Options.MaximumDepth || !_sections.Add(offset))
            { throw new InvalidDataException("Cyclic or excessive PDF cross-reference history."); }
        }

        private PdfCrossReferenceSection ReadTable(PdfSyntax syntax, CancellationToken token)
        {
            Dictionary<int, PdfXrefEntry> local = [];
            while (true)
            {
                string word = syntax.Word();
                if (word == "trailer") { break; }
                int first = ParseInteger(word), count = ParseInteger(syntax.Word());
                CheckRange(first, count);
                for (int i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    int position = ParseInteger(syntax.Word()), gen = ParseInteger(syntax.Word());
                    string state = syntax.Word();
                    if (gen > 65535 || state is not ("n" or "f")) { throw new InvalidDataException("Invalid PDF cross-reference entry."); }
                    if (!local.TryAdd(first + i, new(state == "n" ? 1 : 0, position, gen)))
                    { throw new InvalidDataException("Overlapping PDF cross-reference subsections."); }
                }
            }
            return new(syntax.Read(), local);
        }

        private PdfCrossReferenceSection ReadXrefStream(PdfObject stream, CancellationToken token)
        {
            PdfValue trailer = stream.Value;
            if (trailer.Get("Type").Name() != "XRef") { throw new InvalidDataException("Expected a PDF cross-reference stream."); }
            ReadOnlyMemory<byte> entries = Decode(stream, token);
            PdfValue[] widths = trailer.Get("W").Items;
            if (widths.Length != 3) { throw new InvalidDataException("Invalid PDF cross-reference widths."); }
            int[] sizes = widths.Select(x => x.Integer()).ToArray();
            if (sizes.Any(x => x < 0 || x > 8)) { throw new InvalidDataException("Invalid PDF cross-reference field size."); }
            PdfValue ranges = trailer.Get("Index");
            int[] index = ranges.Kind == PdfValueKind.Null ? [0, trailer.Get("Size").Integer()] : ranges.Items.Select(x => x.Integer()).ToArray();
            if (index.Length % 2 != 0) { throw new InvalidDataException("Invalid PDF cross-reference index."); }
            Dictionary<int, PdfXrefEntry> local = [];
            int cursor = 0;
            for (int pair = 0; pair < index.Length; pair += 2)
            {
                int first = index[pair], count = index[pair + 1]; CheckRange(first, count);
                for (int i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    int kind = sizes[0] == 0 ? 1 : Field(entries.Span, ref cursor, sizes[0]);
                    int field = Field(entries.Span, ref cursor, sizes[1]), last = Field(entries.Span, ref cursor, sizes[2]);
                    if (kind is < 0 or > 2) { throw new NotSupportedException("Unknown PDF cross-reference entry type."); }
                    if (!local.TryAdd(first + i, new(kind, field, last))) { throw new InvalidDataException("Overlapping PDF cross-reference stream ranges."); }
                }
            }
            if (cursor != entries.Length) { throw new InvalidDataException("Cross-reference stream length mismatch."); }
            return new(trailer, local);
        }

        private void ApplySection(PdfCrossReferenceSection section, bool hybrid)
        {
            if (section.Trailer.Kind != PdfValueKind.Dictionary) { throw new InvalidDataException("Invalid PDF trailer."); }
            foreach ((int number, PdfXrefEntry entry) in section.Entries)
            {
                if (!_xref.TryGetValue(number, out PdfXrefEntry prior) || hybrid && prior.Kind == 0 && entry.Kind == 2)
                { _xref[number] = entry; }
            }
        }

        private void CheckRange(int first, int count)
        { if (first < 0 || count < 0 || (long)first + count > Budget.Options.MaximumObjects) { throw new InvalidDataException("PDF object range exceeds its limit."); } }

        private static int ParseInteger(string text)
        { if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)) { throw new InvalidDataException("Invalid PDF offset or count."); } return value; }

        private static int Field(ReadOnlySpan<byte> data, ref int position, int width)
        {
            if (position > data.Length - width) { throw new InvalidDataException("Truncated cross-reference stream."); }
            ulong value = 0;
            for (int i = 0; i < width; i++) { value = (value << 8) | data[position++]; }
            if (value > int.MaxValue) { throw new InvalidDataException("PDF cross-reference field is too large."); }
            return (int)value;
        }
    }
}
