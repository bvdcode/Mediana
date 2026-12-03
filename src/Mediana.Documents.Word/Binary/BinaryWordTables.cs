// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Word
{
    internal class BinaryWordTables(List<WordBlock> output)
    {
        private readonly List<BinaryWordTableRow> _rows = [];
        private readonly List<IReadOnlyList<WordBlock>> _cells = [];
        private readonly List<WordBlock> _content = [];

        internal void Add(WordParagraph paragraph, char delimiter, ReadOnlySpan<byte> properties)
        {
            bool inTable = false, rowEnd = false;
            BinaryWordModifier sprm = new(properties);
            while (sprm.MoveNext())
            {
                if (sprm.Code == 0x2416) { inTable = sprm.Byte != 0; }
                if (sprm.Code == 0x2417) { rowEnd = sprm.Byte != 0; }
                if (sprm.Code == 0x6649 && BinaryWordData.I32(sprm.Value, 0) > 1)
                { throw new NotSupportedException("Nested binary Word tables are not supported."); }
            }
            if (!inTable && !rowEnd)
            {
                Finish();
                if (delimiter == '\a') { throw new InvalidDataException("A binary Word cell ends outside a table."); }
                output.Add(paragraph);
                return;
            }
            if (rowEnd)
            {
                if (delimiter != '\a' || _content.Count != 0 || _cells.Count == 0)
                { throw new InvalidDataException("Invalid binary Word table row terminator."); }
                _rows.Add(ReadRow(properties));
                _cells.Clear();
            }
            else
            {
                _content.Add(paragraph);
                if (delimiter == '\a')
                {
                    _cells.Add(Array.AsReadOnly(_content.ToArray()));
                    _content.Clear();
                }
            }
        }

        internal void Finish()
        {
            if (_content.Count != 0 || _cells.Count != 0) { throw new InvalidDataException("Unterminated binary Word table."); }
            if (_rows.Count == 0) { return; }
            short[] edges = _rows.SelectMany(row => row.Edges).Distinct().Order().ToArray();
            if (edges.Length > 1024) { throw new InvalidDataException("Excessive binary Word table grid."); }
            Dictionary<short, int> columns = [];
            double[] widths = new double[edges.Length - 1];
            for (int i = 0; i < edges.Length; i++)
            {
                columns.Add(edges[i], i);
                if (i != 0) { widths[i - 1] = (edges[i] - edges[i - 1]) / 20d; }
            }
            List<WordTableRow> rows = new(_rows.Count);
            for (int i = 0; i < _rows.Count; i++)
            {
                BinaryWordTableRow row = _rows[i];
                List<WordTableCell> cells = new(row.Cells.Count);
                for (int cell = 0; cell < row.Cells.Count; cell++)
                {
                    int column = columns[row.Edges[cell]], span = columns[row.Edges[cell + 1]] - column;
                    WordBorder?[] sides = row.CellBorders[cell], borders = row.RowBorders;
                    WordBorders style = new(sides[1] ?? borders[cell == 0 ? 1 : 5], sides[3] ?? borders[cell == row.Cells.Count - 1 ? 3 : 5],
                        sides[0] ?? borders[i == 0 ? 0 : 4], sides[2] ?? borders[i == _rows.Count - 1 ? 2 : 4]);
                    cells.Add(new(row.Cells[cell], column, span, row.Left, row.Right, row.Top, row.Bottom, null, style));
                }
                rows.Add(new(cells.AsReadOnly(), row.Height, row.ExactHeight, row.KeepTogether));
            }
            output.Add(new WordTable(Array.AsReadOnly(widths), rows.AsReadOnly(), edges[0] / 20d, _rows[0].Alignment));
            _rows.Clear();
        }

        private BinaryWordTableRow ReadRow(ReadOnlySpan<byte> properties)
        {
            short[]? edges = null;
            WordBorder?[][] cellBorders = new WordBorder?[_cells.Count][];
            WordBorder?[] rowBorders = new WordBorder?[6];
            double left = 5.4, right = 5.4, top = 0, bottom = 0, height = 0;
            bool keep = false, exact = false;
            WordAlignment alignment = WordAlignment.Left;
            BinaryWordModifier sprm = new(properties);
            while (sprm.MoveNext())
            {
                switch (sprm.Code)
                {
                    case 0x5400 or 0x548a: alignment = BinaryWordStyles.Alignment(sprm.Unsigned); break;
                    case 0x3403 or 0x3466: keep = sprm.Byte != 0; break;
                    case 0x9407:
                        exact = sprm.Signed < 0;
                        height = Math.Abs((int)sprm.Signed) / 20d;
                        break;
                    case 0xd605: ReadBorders(sprm.Value, rowBorders, 4); break;
                    case 0xd613: ReadBorders(sprm.Value, rowBorders, 8); break;
                    case 0xd634:
                        ReadOnlySpan<byte> value = BinaryWordData.Slice(sprm.Value, 0, 6);
                        if (value[3] is not (0 or 3)) { throw new NotSupportedException("Unsupported binary Word table padding units."); }
                        double padding = value[3] == 0 ? 0 : BinaryWordData.U16(value, 4) / 20d;
                        if ((value[2] & 1) != 0) { top = padding; }
                        if ((value[2] & 2) != 0) { left = padding; }
                        if ((value[2] & 4) != 0) { bottom = padding; }
                        if ((value[2] & 8) != 0) { right = padding; }
                        break;
                    case 0xd608:
                        int count = sprm.Byte;
                        if (count != _cells.Count || count is < 1 or > 63)
                        { throw new InvalidDataException("Binary Word table grid and cell count disagree."); }
                        edges = new short[count + 1];
                        for (int i = 0; i <= count; i++)
                        {
                            edges[i] = BinaryWordData.I16(sprm.Value, 1 + i * 2);
                            if (i > 0 && edges[i] <= edges[i - 1]) { throw new NotSupportedException("Binary Word table has nonpositive cell width."); }
                        }
                        int start = 1 + 2 * edges.Length;
                        for (int i = 0; i < count; i++)
                        {
                            WordBorder?[] sides = new WordBorder?[4];
                            if (sprm.Value.Length >= start + (i + 1) * 20)
                            {
                                ReadOnlySpan<byte> info = sprm.Value.Slice(start + i * 20, 20);
                                if ((BinaryWordData.U16(info, 0) & 0x63) != 0) { throw new NotSupportedException("Merged binary Word table cells are not supported."); }
                                ReadBorders(info[4..], sides, 4);
                            }
                            cellBorders[i] = sides;
                        }
                        break;
                }
            }
            if (edges is null) { throw new NotSupportedException("Binary Word table rows require an explicit grid."); }
            return new(edges, Array.AsReadOnly(_cells.ToArray()), rowBorders, cellBorders, left, right, top, bottom, height, exact, keep, alignment);
        }

        private static void ReadBorders(ReadOnlySpan<byte> source, WordBorder?[] output, int size)
        {
            for (int i = 0; i < output.Length; i++)
            {
                ReadOnlySpan<byte> edge = BinaryWordData.Slice(source, size * i, size);
                int offset = size == 4 ? 0 : 4;
                int width = edge[offset], type = edge[offset + 1];
                if (type is 0 or 255 || width == 0) { continue; }
                if (type is not (1 or 3)) { throw new NotSupportedException("Unsupported binary Word table border style."); }
                Rgba32 color = size == 4 ? BinaryWordStyles.IndexedColor(edge[2]) : new(edge[0], edge[1], edge[2]);
                output[i] = new(width / 8d, color, type == 3);
            }
        }
    }
}
