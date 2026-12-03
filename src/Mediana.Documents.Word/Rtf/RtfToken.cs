// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal readonly ref struct RtfToken(RtfTokenKind kind, ReadOnlySpan<byte> text = default, int? value = null)
    {
        internal RtfTokenKind Kind { get; } = kind;
        internal ReadOnlySpan<byte> Text { get; } = text;
        internal int? Value { get; } = value;
    }
}
