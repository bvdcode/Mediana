// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal readonly record struct RtfGroup(WordRunFormat Run, WordParagraphFormat Paragraph, RtfDestination Destination,
        int Font, int CodePage, int UnicodeFallback, bool Start = true, bool IgnoreUnknown = false);
}
