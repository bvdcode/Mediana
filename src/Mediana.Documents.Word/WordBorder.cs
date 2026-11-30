// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Word
{
    internal record WordBorder(double Width, Rgba32 Color, bool IsDouble = false)
    {
        internal void Paint(List<WordPaint> paint, double x, double y, double length, bool vertical)
        {
            if (Width == 0 || length <= 0) { return; }
            double stroke = IsDouble ? Width / 3 : Width;
            AddStroke(0);
            if (IsDouble) { AddStroke(Width - stroke); }

            void AddStroke(double offset)
            {
                paint.Add(vertical ? new WordRectanglePaint(x + offset, y, stroke, length, Color)
                    : new WordRectanglePaint(x, y + offset, length, stroke, Color));
            }
        }
    }
}
