// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal record WordLaidOutTableCell(WordTableCell Cell, int Row, double X, double Width, double ContentHeight, IReadOnlyList<WordPaint> Paint)
    {
        internal int EndRow => Row + Cell.RowSpan;
        internal double RequiredHeight => ContentHeight + Cell.Top + Cell.Bottom;
    }
}
