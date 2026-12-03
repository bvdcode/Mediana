// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using System.Xml.Linq;
using static Mediana.Documents.OpenDocument.OpenDocumentXml;

namespace Mediana.Documents.OpenDocument
{
    internal class OpenDocumentSheets(OpenDocumentPackage package, OpenDocumentTextLayout text, WordReaderOptions options)
    {
        private static int MaximumColumns => Array.MaxLength;
        private static int MaximumRows => Array.MaxLength;
        private int _renderedCells;

        internal WordDocument Read()
        {
            List<WordSection> sections = [];
            WordMarginContent empty = new([], [], []);
            foreach (XElement sheet in package.Body.Elements(Table + "table"))
            {
                package.Token.ThrowIfCancellationRequested();
                if (sections.Count >= options.MaximumBlocks) { throw new InvalidDataException("OpenDocument exceeds its sheet limit."); }
                string? style = (string?)sheet.Attribute(Table + "style-name");
                WordPageGeometry geometry = package.Styles.Geometry(package.Styles.MasterFor("table", style), options.DefaultPageSize ?? WordPageSize.A4);
                WordTable? layout = Sheet(sheet, geometry);
                sections.Add(new(layout is null ? [] : [layout], geometry, empty, empty, WordSectionStart.NextPage, false, false));
            }
            if (sections.Count == 0) { throw new InvalidDataException("OpenDocument has no sheets."); }
            return new(sections.AsReadOnly(), []);
        }

        private WordTable? Sheet(XElement sheet, WordPageGeometry geometry)
        {
            List<WordTableRow> rows = [];
            int lastContentColumn = 0, pendingRows = 0;
            WordTableRow blank = new([], new WordRunFormat().Size, false, false);
            foreach (XElement row in Elements(sheet, "table-row", "table-rows", "table-row-group", "table-header-rows"))
            {
                package.Token.ThrowIfCancellationRequested();
                int repeat = Repeat(row, Table + "number-rows-repeated", MaximumRows);
                List<WordTableCell> cells = [];
                int column = 0;
                foreach (XElement cell in row.Elements().Where(node => node.Name == Table + "table-cell" || node.Name == Table + "covered-table-cell"))
                {
                    package.Token.ThrowIfCancellationRequested();
                    int repetitions = Repeat(cell, Table + "number-columns-repeated", MaximumColumns);
                    if (repetitions > MaximumColumns - column) { throw new InvalidDataException("OpenDocument row exceeds the column limit."); }
                    if (cell.Name == Table + "table-cell" && HasContent(cell))
                    {
                        int span = Repeat(cell, Table + "number-columns-spanned", MaximumColumns - column);
                        if (Repeat(cell, Table + "number-rows-spanned", MaximumRows) != 1 || span != 1 && repetitions != 1)
                        { throw new NotSupportedException("Vertically merged and repeated spanning OpenDocument cells are not supported."); }
                        IEnumerable<XElement> paragraphs = cell.Elements(Text + "p");
                        IReadOnlyList<WordBlock> blocks = paragraphs.Any() ? text.Blocks(paragraphs) : [text.Plain(CachedValue(cell))];
                        string? style = (string?)cell.Attribute(Table + "style-name");
                        string? background = package.Styles.Property("table-cell", style, Style + "table-cell-properties", Fo + "background-color");
                        double padding = CellLength(style, "padding");
                        WordBorders borders = Borders(style);
                        for (int offset = 0; offset < repetitions; offset++)
                        {
                            if (cells.Count >= options.MaximumBlocks) { throw new InvalidDataException("OpenDocument row exceeds its preview cell limit."); }
                            cells.Add(new(blocks, column + offset, span, padding, padding, padding, padding,
                                background is null or "transparent" ? null : Color(background), borders));
                        }
                        lastContentColumn = Math.Max(lastContentColumn, column + Math.Max(repetitions, span));
                    }
                    column += repetitions;
                }
                if (cells.Count == 0)
                {
                    if (repeat > MaximumRows - pendingRows) { throw new InvalidDataException("OpenDocument exceeds its row limit."); }
                    pendingRows += repeat;
                    continue;
                }
                if ((long)repeat * cells.Count > options.MaximumBlocks - _renderedCells)
                { throw new InvalidDataException("OpenDocument workbook exceeds its preview cell limit."); }
                _renderedCells += repeat * cells.Count;
                string? rowStyle = (string?)row.Attribute(Table + "style-name");
                string? height = package.Styles.Property("table-row", rowStyle, Style + "table-row-properties", Style + "row-height");
                if ((long)rows.Count + pendingRows + repeat > options.MaximumBlocks)
                { throw new InvalidDataException("OpenDocument worksheet exceeds the preview row limit."); }
                for (int i = 0; i < pendingRows; i++) { rows.Add(blank); }
                pendingRows = 0;
                WordTableRow entry = new(cells.AsReadOnly(), height is null ? 0 : Points(height), false, false);
                for (int i = 0; i < repeat; i++) { rows.Add(entry); }
            }
            if (lastContentColumn == 0) { return null; }
            double[] widths = new double[lastContentColumn];
            int index = 0;
            foreach (XElement column in Elements(sheet, "table-column", "table-columns", "table-column-group", "table-header-columns"))
            {
                if (index == widths.Length) { break; }
                int repeat = Repeat(column, Table + "number-columns-repeated", MaximumColumns);
                string? style = (string?)column.Attribute(Table + "style-name");
                string? width = package.Styles.Property("table-column", style, Style + "table-column-properties", Style + "column-width");
                int count = Math.Min(repeat, widths.Length - index);
                widths.AsSpan(index, count).Fill(width is null ? 64 : WordFormatReader.Positive(Points(width)));
                index += count;
            }
            widths.AsSpan(index).Fill(64);
            double available = geometry.Width - geometry.Left - geometry.Right, used = widths.Sum();
            if (used > available)
            {
                for (int j = 0; j < widths.Length; j++) { widths[j] *= available / used; }
            }
            return new(Array.AsReadOnly(widths), rows.AsReadOnly(), 0, WordAlignment.Left);
        }

        private static bool HasContent(XElement cell) => cell.Elements(Text + "p").Any(p => p.Value.Length != 0 || p.HasElements)
            || (string?)cell.Attribute(Office + "value-type") is not (null or "void")
            || cell.Attribute(Table + "formula") is not null;

        private static string CachedValue(XElement cell)
        {
            string? type = (string?)cell.Attribute(Office + "value-type");
            return type switch
            {
                "float" or "percentage" or "currency" => (string?)cell.Attribute(Office + "value")
                    ?? throw new InvalidDataException("OpenDocument cell has no cached number."),
                "boolean" => ((string?)cell.Attribute(Office + "boolean-value")) switch
                {
                    "true" or "1" => "TRUE",
                    "false" or "0" => "FALSE",
                    _ => throw new InvalidDataException("Invalid OpenDocument cached boolean.")
                },
                "date" => (string?)cell.Attribute(Office + "date-value") ?? throw new InvalidDataException("OpenDocument cell has no stored date."),
                "time" => (string?)cell.Attribute(Office + "time-value") ?? throw new InvalidDataException("OpenDocument cell has no stored time."),
                "string" => (string?)cell.Attribute(Office + "string-value") ?? string.Empty,
                null when cell.Attribute(Table + "formula") is not null => throw new NotSupportedException("OpenDocument formula has no stored result."),
                null or "void" => string.Empty,
                _ => throw new NotSupportedException("Unsupported OpenDocument cell value type: " + type)
            };
        }

        private double CellLength(string? style, string field) =>
            package.Styles.Property("table-cell", style, Style + "table-cell-properties", Fo + field) is string value
                ? Math.Max(0, Points(value)) : 0;

        private WordBorders Borders(string? style) => new(Border(style, "left"), Border(style, "right"), Border(style, "top"), Border(style, "bottom"));

        private IEnumerable<XElement> Elements(XElement parent, string element, string container, string group, string header)
        {
            foreach (XElement node in parent.Elements())
            {
                package.Token.ThrowIfCancellationRequested();
                if (node.Name == Table + element) { yield return node; }
                else if (node.Name == Table + container || node.Name == Table + group || node.Name == Table + header)
                {
                    foreach (XElement child in Elements(node, element, container, group, header)) { yield return child; }
                }
            }
        }

        private WordBorder? Border(string? style, string edge)
        {
            XName properties = Style + "table-cell-properties";
            string? value = package.Styles.Property("table-cell", style, properties, Fo + "border-" + edge)
                ?? package.Styles.Property("table-cell", style, properties, Fo + "border");
            if (value is null or "none") { return null; }
            string[] parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3 || parts[1] is not ("solid" or "double"))
            { throw new NotSupportedException("Unsupported OpenDocument cell border: " + value); }
            return new(Math.Max(0, Points(parts[0])), Color(parts[2]), parts[1] == "double");
        }
    }
}
