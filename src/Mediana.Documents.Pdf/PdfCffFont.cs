// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;
using Mediana.Drawing.Fonts;

namespace Mediana.Documents.Pdf
{
    internal record PdfCffFont(CffFont Font, int[]? Glyphs, PdfGlyphMetrics Metrics) : PdfFont(Metrics)
    {
        internal const int Units = 1000;
        private readonly Dictionary<int, VectorPath> _outlines = [];

        internal VectorPath Outline(int code)
        {
            int glyph = Metrics.Composite ? Font.CidGlyph(code) : Glyphs![code];
            if (!_outlines.TryGetValue(glyph, out VectorPath? outline)) { _outlines.Add(glyph, outline = Font.Outline(glyph)); }
            return outline;
        }
    }
}
