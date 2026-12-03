// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal record WordDrawing(double Width, double Height, IReadOnlyList<WordPaint> Paint, WordRunFormat Style) : WordInline(Style);
}
