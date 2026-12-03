// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal record BinaryWordTableRow(short[] Edges, IReadOnlyList<IReadOnlyList<WordBlock>> Cells, WordBorder?[] RowBorders,
        WordBorder?[][] CellBorders, double Left, double Right, double Top, double Bottom, double Height,
        bool ExactHeight, bool KeepTogether, WordAlignment Alignment);
}
