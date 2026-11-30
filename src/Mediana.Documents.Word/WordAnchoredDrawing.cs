// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal record WordAnchoredDrawing(WordInline Drawing, string HorizontalOrigin, string VerticalOrigin, double X,
        double Y, double Height, bool Behind, uint Order, double? WrapBottom) : WordInline(Drawing.Format);
}
