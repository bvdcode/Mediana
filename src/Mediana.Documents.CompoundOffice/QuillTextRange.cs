// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.CompoundOffice
{
    internal readonly record struct QuillTextRange(int End, ReadOnlyMemory<byte> Style);
}
