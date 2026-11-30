// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Xml.Linq;

namespace Mediana.Documents.Word
{
    internal partial class WordContentReader
    {
        private WordTable Table(XElement table, string part)
        {
            WordTableStyle style = styles.Table(table.Element(W + "tblPr"));
            XElement properties = style.Properties;
            double[] columns = table.Element(W + "tblGrid")?.Elements(W + "gridCol")
                .Select(item => WordFormatReader.Positive(context.Length(item, "w"))).ToArray()
                ?? throw new NotSupportedException("Word tables require an explicit column grid.");
            if (columns.Length == 0) { throw new InvalidDataException("Empty Word table grid."); }
            List<WordTableRow> rows = [];
            Dictionary<int, (int Row, List<WordTableCell> Cells, int Index)> merges = [];
            XElement[] sourceRows = TableChildren(table, W + "tr").ToArray();
            for (int rowIndex = 0; rowIndex < sourceRows.Length; rowIndex++)
            {
                XElement row = sourceRows[rowIndex];
                XElement? rowProperties = row.Element(W + "trPr"), height = rowProperties?.Element(W + "trHeight");
                List<WordTableCell> cells = [];
                int firstColumn = WordReadContext.Integer(context.Value(rowProperties?.Element(W + "gridBefore")) ?? "0");
                int trailingColumns = WordReadContext.Integer(context.Value(rowProperties?.Element(W + "gridAfter")) ?? "0");
                if (firstColumn < 0 || trailingColumns < 0 || firstColumn >= columns.Length - trailingColumns)
                { throw new InvalidDataException("Invalid omitted columns in Word table row."); }
                int endColumn = columns.Length - trailingColumns;
                int column = firstColumn;
                foreach (XElement cell in TableChildren(row, W + "tc"))
                {
                    XElement? cellProperties = cell.Element(W + "tcPr");
                    XElement? merge = cellProperties?.Element(W + "vMerge");
                    int span = WordReadContext.Integer(context.Value(cellProperties?.Element(W + "gridSpan")) ?? "1");
                    if (span < 1 || span > endColumn - column) { throw new InvalidDataException("Invalid Word cell grid span."); }
                    XElement formatting = style.Cell(rowIndex, sourceRows.Length, column, span, columns.Length);
                    XElement? tableProperties = formatting.Element(W + "tblPr");
                    XElement effectiveCell = new(W + "tcPr");
                    WordStyles.Merge(effectiveCell, formatting.Element(W + "tcPr"));
                    WordStyles.Merge(effectiveCell, cellProperties);
                    XElement? tableBorders = tableProperties?.Element(W + "tblBorders");
                    XElement margins = new(W + "tcMar");
                    WordStyles.Merge(margins, tableProperties?.Element(W + "tblCellMar"));
                    WordStyles.Merge(margins, effectiveCell.Element(W + "tcMar"));
                    XElement borders = new(W + "tcBorders");
                    CopyBorder("top", rowIndex == 0 ? "top" : "insideH");
                    CopyBorder("bottom", rowIndex == sourceRows.Length - 1 ? "bottom" : "insideH");
                    CopyBorder("left", column == firstColumn ? "left" : "insideV");
                    CopyBorder("right", column + span == endColumn ? "right" : "insideV");
                    WordStyles.Merge(borders, effectiveCell.Element(W + "tcBorders"));
                    WordBorders resolvedBorders = _formats.Borders(borders);
                    if (merge is not null && (context.Value(merge) is null or "continue"))
                    {
                        if (!merges.TryGetValue(column, out (int Row, List<WordTableCell> Cells, int Index) start))
                        { throw new InvalidDataException("A Word vertical cell merge has no starting cell."); }
                        WordTableCell origin = start.Cells[start.Index];
                        if (origin.Span != span || start.Row + origin.RowSpan != rowIndex)
                        { throw new InvalidDataException("A Word vertical cell merge does not continue over the same grid columns."); }
                        start.Cells[start.Index] = origin with
                        {
                            RowSpan = origin.RowSpan + 1,
                            Borders = origin.Borders with { Bottom = resolvedBorders.Bottom }
                        };
                    }
                    else
                    {
                        if (merge is not null)
                        {
                            if (context.Value(merge) != "restart") { throw new InvalidDataException("Invalid Word vertical cell merge value."); }
                            merges[column] = (rowIndex, cells, cells.Count);
                        }
                        cells.Add(new(Blocks(cell, part, formatting), column, span,
                            Margin("left", 5.4), Margin("right", 5.4), Margin("top", 0), Margin("bottom", 0),
                            _formats.Shading(effectiveCell.Element(W + "shd") ?? tableProperties?.Element(W + "shd")), resolvedBorders));
                    }
                    column += span;

                    double Margin(string name, double defaultValue) => context.Length(margins.Element(W + name), "w", defaultValue);
                    void CopyBorder(string target, string source)
                    {
                        if (tableBorders?.Element(W + source) is XElement border) { borders.Add(new XElement(W + target, border.Attributes())); }
                    }
                }
                if (column != endColumn) { throw new InvalidDataException("Word table cells do not cover their declared row grid."); }
                rows.Add(new(cells.AsReadOnly(), context.Length(height, "val"), context.Attribute(height, "hRule") == "exact",
                    WordReadContext.On(rowProperties?.Element(W + "cantSplit"))));
            }
            return new(Array.AsReadOnly(columns), rows.AsReadOnly(), context.Length(properties?.Element(W + "tblInd"), "w"),
                WordFormatReader.Alignment(context.Value(properties?.Element(W + "jc"))));
        }

        private IEnumerable<XElement> TableChildren(XElement parent, XName kind)
        {
            foreach (XElement element in parent.Elements())
            {
                context.Token.ThrowIfCancellationRequested();
                if (element.Name == kind) { yield return element; }
                else if (element.Name == W + "sdt" && element.Element(W + "sdtContent") is XElement content)
                {
                    foreach (XElement child in TableChildren(content, kind)) { yield return child; }
                }
            }
        }
    }
}
