// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;
using Mediana.Drawing.Fonts;

namespace Mediana.Documents.Pdf
{
    internal record PdfCffFont(CffFont Font, int[]? Glyphs, IReadOnlyDictionary<int, double> Widths, double DefaultWidth, bool Composite)
        : PdfFont(Widths, DefaultWidth, Composite)
    {
        internal const int Units = 1000;
        private readonly Dictionary<int, VectorPath> _outlines = [];
        internal override double WidthScale => 1d / Units;

        internal VectorPath Outline(int code)
        {
            int glyph = Composite ? Font.CidGlyph(code) : Glyphs![code];
            if (!_outlines.TryGetValue(glyph, out VectorPath? outline)) { _outlines.Add(glyph, outline = Font.Outline(glyph)); }
            return outline;
        }
    }
}
