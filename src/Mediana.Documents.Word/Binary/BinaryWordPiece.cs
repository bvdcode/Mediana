// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal readonly record struct BinaryWordPiece(int Start, int End, int FileOffset, int BytesPerCharacter, ReadOnlyMemory<byte> Properties);
}
