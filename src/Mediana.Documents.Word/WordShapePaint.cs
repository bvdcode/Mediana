// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Word
{
    internal record WordShapePaint(VectorPath Path, Rgba32? Fill, Rgba32? Stroke, double StrokeWidth) : WordPaint
    {
        internal StrokeStyle? Pen { get; init; }
    }
}
