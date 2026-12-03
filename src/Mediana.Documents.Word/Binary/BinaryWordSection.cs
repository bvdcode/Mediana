// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal readonly record struct BinaryWordSection(int Start, int End, WordPageGeometry Geometry, WordSectionStart Break, bool TitlePage);
}
