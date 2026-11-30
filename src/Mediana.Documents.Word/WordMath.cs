// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal record WordMath(WordMathKind Kind, WordRunFormat Format, string Text, IReadOnlyList<WordMath> Children) : WordInline(Format);
}
