// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal readonly record struct BinaryWordDrawingPlacement(int ShapeId, string Horizontal, string Vertical, double X,
        double Y, double Width, double Height, bool Behind, int Wrap);
}
