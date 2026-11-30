// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal class WordMarginLayout(WordFlowBuilder flow)
    {
        private readonly Dictionary<(IReadOnlyList<WordBlock> Blocks, double Width), (IReadOnlyList<WordPaint> Paint, double Height)> _cache = [];

        internal WordGroupPaint? Place(WordSection section, bool first, int pageIndex, bool footer)
        {
            WordPageGeometry geometry = section.Geometry;
            WordMarginContent margin = footer ? section.Footer : section.Header;
            IReadOnlyList<WordBlock> blocks = first && section.DistinctFirstPage ? margin.First
                : pageIndex % 2 == 1 && section.DistinctEvenPages ? margin.Even : margin.Default;
            if (blocks.Count == 0) { return null; }
            double width = geometry.Width - geometry.Left - geometry.Right;
            if (!_cache.TryGetValue((blocks, width), out (IReadOnlyList<WordPaint> Paint, double Height) placed))
            {
                placed = WordFlowBuilder.Stack(flow.Build(blocks, width));
                _cache.Add((blocks, width), placed);
            }
            double y = footer ? geometry.Height - geometry.Footer - placed.Height : geometry.Header;
            return new(placed.Paint, geometry.Left, y);
        }

        internal double BodyTop(WordSection section, bool first, int pageIndex)
        {
            WordPageGeometry geometry = section.Geometry;
            double top = geometry.Top;
            if (Place(section, first, pageIndex, false) is WordGroupPaint header)
            {
                foreach ((WordAnchorPaint drawing, double paragraphY) in WordAnchorPaint.Collect(header.Children, header.Y))
                {
                    if (drawing.Anchor.WrapBottom is double distance)
                    { top = Math.Max(top, drawing.Place(geometry, paragraphY).Y + drawing.Anchor.Height + distance); }
                }
            }
            if (top >= geometry.Height - geometry.Bottom) { throw new InvalidDataException("Word header leaves no space for body text."); }
            return top;
        }
    }
}
