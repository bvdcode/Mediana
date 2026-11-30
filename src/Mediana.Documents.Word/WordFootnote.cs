// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal record WordFootnote(int Id, string Label, bool BeneathText)
    {
        internal IReadOnlyList<WordBlock> Blocks { get; set; } = [];
    }
}
