// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal record WordAnchorPaint(WordAnchoredDrawing Anchor, IReadOnlyList<WordPaint> Paint) : WordPaint
    {
        internal (double X, double Y) Place(WordPageGeometry page, double paragraphY) =>
            (Anchor.X + (Anchor.HorizontalOrigin == "page" ? 0 : page.Left),
                Anchor.Y + (Anchor.VerticalOrigin switch
                {
                    "page" => 0,
                    "margin" => page.Top,
                    "paragraph" => paragraphY,
                    _ => throw new InvalidDataException("Invalid Word drawing anchor origin.")
                }));

        internal static IEnumerable<(WordAnchorPaint Drawing, double ParagraphY)> Collect(IReadOnlyList<WordPaint> paint, double y = 0)
        {
            foreach (WordPaint command in paint)
            {
                if (command is WordAnchorPaint marker) { yield return (marker, y); }
                if (command is WordGroupPaint group)
                {
                    foreach ((WordAnchorPaint drawing, double paragraphY) in Collect(group.Children, y + group.Y))
                    { yield return (drawing, paragraphY); }
                }
            }
        }
    }
}
