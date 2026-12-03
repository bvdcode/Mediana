// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Word
{
    internal class WordAnchorLayout(WordFlowBuilder flow)
    {
        internal WordAnchorPaint Layout(WordAnchoredDrawing drawing) => drawing.Drawing switch
        {
            WordPicture picture => new(drawing, [new WordImagePaint(picture, 0, 0)]),
            WordDrawing composite => new(drawing, composite.Paint),
            WordShape shape => new(drawing, Shape(shape)),
            _ => throw new InvalidDataException("Unsupported Word drawing.")
        };

        private IReadOnlyList<WordPaint> Shape(WordShape shape)
        {
            float width = (float)shape.Width, height = (float)shape.Height;
            VectorPath path = new VectorPath().RoundedRectangle(0, 0, width, height, shape.Rounded ? Math.Min(width, height) * .16667f : 0);
            WordShapePaint geometry = new(path, shape.Fill, shape.Stroke, shape.StrokeWidth);
            if (shape.Blocks.Count == 0) { return [geometry]; }
            double innerWidth = Math.Max(0, shape.Width - shape.Insets.Left - shape.Insets.Right);
            double innerHeight = Math.Max(0, shape.Height - shape.Insets.Top - shape.Insets.Bottom);
            (IReadOnlyList<WordPaint> paint, double heightUsed) = WordFlowBuilder.Stack(flow.Build(shape.Blocks, innerWidth));
            double free = Math.Max(0, innerHeight - heightUsed);
            double y = shape.Insets.Top + (shape.VerticalAlignment switch
            {
                "t" => 0,
                "ctr" => free / 2,
                "b" => free,
                _ => throw new NotSupportedException("Unsupported Word shape text alignment.")
            });
            return [geometry, new WordGroupPaint(paint, shape.Insets.Left, y)];
        }
    }
}
