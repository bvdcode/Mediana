// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal record BinaryWordStyle(int Parent, ReadOnlyMemory<byte> Paragraph, ReadOnlyMemory<byte> Character);
}
