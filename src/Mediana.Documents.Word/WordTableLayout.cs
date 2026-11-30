// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Word
{
    internal class WordTableLayout(WordFlowBuilder flow, CancellationToken token)
    {
        internal IReadOnlyList<WordFlowBlock> Build(WordTable table, double available, int depth)
        {
            double[] columns = Offsets(table.Columns);
            double tableWidth = columns[^1];
            double indent = table.Alignment switch
            {
                WordAlignment.Left => table.Indent,
                WordAlignment.Center => (available - tableWidth) / 2,
                WordAlignment.Right => available - tableWidth,
                WordAlignment.Justify => throw new NotSupportedException("Justified Word tables are not supported."),
                _ => throw new ArgumentOutOfRangeException(nameof(table))
            };
            double[] heights = new double[table.Rows.Count];
            List<WordLaidOutTableCell> cells = [];
            for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
            {
                token.ThrowIfCancellationRequested();
                WordTableRow row = table.Rows[rowIndex];
                heights[rowIndex] = row.MinimumHeight;
                foreach (WordTableCell cell in row.Cells)
                {
                    double start = columns[cell.Column];
                    double width = columns[cell.Column + cell.Span] - start;
                    double innerWidth = width - cell.Left - cell.Right;
                    if (innerWidth <= 0 && cell.Blocks.Any(block => block is not WordParagraph { Content.Count: 0 }))
                    { throw new InvalidDataException("Word cell margins leave no content width."); }
                    (IReadOnlyList<WordPaint> paint, double height) = WordFlowBuilder.Stack(flow.Build(cell.Blocks, Math.Max(0, innerWidth), depth));
                    WordLaidOutTableCell placed = new(cell, rowIndex, indent + start, width, height, paint);
                    if (!row.ExactHeight && cell.RowSpan == 1) { heights[rowIndex] = Math.Max(heights[rowIndex], placed.RequiredHeight); }
                    cells.Add(placed);
                }
            }

            foreach (WordLaidOutTableCell cell in cells)
            {
                if (cell.Cell.RowSpan == 1) { continue; }
                token.ThrowIfCancellationRequested();
                double covered = 0;
                int lastFlexible = -1;
                for (int row = cell.Row; row < cell.EndRow; row++)
                {
                    covered += heights[row];
                    if (!table.Rows[row].ExactHeight) { lastFlexible = row; }
                }
                if (lastFlexible >= 0 && covered < cell.RequiredHeight) { heights[lastFlexible] += cell.RequiredHeight - covered; }
            }

            double[] tops = Offsets(heights);
            List<WordPaint>?[] paintRows = new List<WordPaint>?[heights.Length];
            foreach (WordLaidOutTableCell cell in cells)
            {
                token.ThrowIfCancellationRequested();
                for (int row = cell.Row; row < cell.EndRow; row++)
                {
                    if (heights[row] <= 0) { continue; }
                    List<WordPaint> paint = paintRows[row] ??= [];
                    PaintSlice(paint, cell, tops[row] - tops[cell.Row], heights[row], tops[cell.EndRow] - tops[cell.Row],
                        tops[row + 1] == tops[cell.EndRow], table.Rows[row].ExactHeight);
                }
            }

            List<WordFlowBlock> result = [];
            for (int row = 0; row < heights.Length; row++)
            {
                double height = heights[row];
                if (!double.IsFinite(height) || height < 0) { throw new InvalidDataException("Word table row height must be finite and nonnegative."); }
                if (height == 0) { continue; }
                IReadOnlyList<WordPaint> paint = paintRows[row]?.AsReadOnly() ?? (IReadOnlyList<WordPaint>)[];
                result.Add(new(Array.AsReadOnly(new[] { new WordLine(paint, height, false) }), 0, 0, false, true, false, false));
            }
            return result.AsReadOnly();
        }

        private static void PaintSlice(List<WordPaint> paint, WordLaidOutTableCell placed, double offset, double height,
            double fullHeight, bool last, bool exact)
        {
            WordTableCell cell = placed.Cell;
            double x = placed.X, width = placed.Width, contentWidth = width - cell.Left - cell.Right;
            if (cell.Shading is Rgba32 fill) { paint.Add(new WordRectanglePaint(x, 0, width, height, fill)); }
            if (!exact && cell.RowSpan == 1)
            {
                paint.Add(new WordGroupPaint(placed.Paint, x + cell.Left, cell.Top));
            }
            else
            {
                double start = Math.Max(cell.Top, offset);
                double end = Math.Min(fullHeight - cell.Bottom, offset + height);
                if (contentWidth > 0 && end > start && start < cell.Top + placed.ContentHeight)
                {
                    WordPaint content = new WordGroupPaint(placed.Paint, 0, cell.Top - start);
                    paint.Add(new WordGroupPaint(Array.AsReadOnly(new[] { content }), x + cell.Left, start - offset, contentWidth, end - start));
                }
            }

            WordBorders borders = cell.Borders;
            Border(borders.Left, x, 0, true);
            Border(borders.Right, x + width - (borders.Right?.Width ?? 0), 0, true);
            if (offset == 0) { Border(borders.Top, x, 0, false); }
            if (last) { Border(borders.Bottom, x, height - (borders.Bottom?.Width ?? 0), false); }

            void Border(WordBorder? border, double bx, double by, bool vertical)
            {
                if (border is null || border.Width == 0) { return; }
                paint.Add(new WordRectanglePaint(bx, by, vertical ? border.Width : width, vertical ? height : border.Width, border.Color));
            }
        }

        private static double[] Offsets(IReadOnlyList<double> sizes)
        {
            double[] offsets = new double[sizes.Count + 1];
            for (int i = 0; i < sizes.Count; i++) { offsets[i + 1] = offsets[i] + sizes[i]; }
            return offsets;
        }
    }
}
