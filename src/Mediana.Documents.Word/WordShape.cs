// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Word
{
    internal record WordShape(double Width, double Height, bool Rounded, Rgba32? Fill, Rgba32? Stroke, double StrokeWidth,
        IReadOnlyList<WordBlock> Blocks, (double Left, double Right, double Top, double Bottom) Insets,
        string VerticalAlignment, WordRunFormat Format) : WordInline(Format);
}
