// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal record BinaryWordListLevel(int Start, byte NumberFormat, byte Follow, int RestartAfter, bool Legal,
        string Pattern, ushort[] Positions, ReadOnlyMemory<byte> Paragraph, ReadOnlyMemory<byte> Character);
}
