// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;

namespace Mediana.Documents.Word
{
    internal class WordMathLayout(WordFonts fonts, CancellationToken token)
    {
        internal (IReadOnlyList<WordPaint> Paint, double Width, double Ascent, double Descent) Layout(WordMath math, double scale = 1)
        {
            token.ThrowIfCancellationRequested();
            List<WordPaint> paint = [];
            double width = 0, ascent = 0, descent = 0;
            double em = math.Format.Size * scale;
            switch (math.Kind)
            {
                case WordMathKind.Run:
                    WordRunFormat format = math.Format with { Size = em, Baseline = 0 };
                    foreach (Rune character in math.Text.EnumerateRunes())
                    {
                        WordAtom atom = fonts.Character(format, character);
                        if (atom.Path is { CommandCount: > 0 } path)
                        { paint.Add(new WordGlyphPaint(path, width, 0, atom.Scale, format.Color)); }
                        width += atom.Advance;
                        ascent = Math.Max(ascent, atom.Ascent);
                        descent = Math.Max(descent, atom.Descent);
                    }
                    break;
                case WordMathKind.Row:
                    foreach (WordMath child in math.Children)
                    {
                        (IReadOnlyList<WordPaint> Paint, double Width, double Ascent, double Descent) box = Layout(child, scale);
                        Place(box, width, 0);
                    }
                    break;
                case WordMathKind.Subscript:
                case WordMathKind.Superscript:
                    (IReadOnlyList<WordPaint> Paint, double Width, double Ascent, double Descent) basis = Layout(math.Children[0], scale);
                    Place(basis, 0, 0);
                    (IReadOnlyList<WordPaint> Paint, double Width, double Ascent, double Descent) script = Layout(math.Children[1], scale * .7);
                    Place(script, basis.Width, math.Kind == WordMathKind.Subscript ? em * .23 : -em * .45);
                    break;
                case WordMathKind.Fraction:
                    (IReadOnlyList<WordPaint> Paint, double Width, double Ascent, double Descent) numerator = Layout(math.Children[0], scale * .85);
                    (IReadOnlyList<WordPaint> Paint, double Width, double Ascent, double Descent) denominator = Layout(math.Children[1], scale * .85);
                    double bar = -em * .24, thickness = Math.Max(.4, em / 18), gap = em * .11;
                    width = Math.Max(numerator.Width, denominator.Width) + 2 * gap;
                    Place(numerator, (width - numerator.Width) / 2, bar - gap - numerator.Descent);
                    Place(denominator, (width - denominator.Width) / 2, bar + thickness + gap + denominator.Ascent);
                    paint.Add(new WordRectanglePaint(0, bar, width, thickness, math.Format.Color));
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(math));
            }
            return (paint.AsReadOnly(), width, ascent, descent);

            void Place((IReadOnlyList<WordPaint> Paint, double Width, double Ascent, double Descent) box, double x, double y)
            {
                paint.Add(new WordGroupPaint(box.Paint, x, y));
                width = Math.Max(width, x + box.Width);
                ascent = Math.Max(ascent, box.Ascent - y);
                descent = Math.Max(descent, box.Descent + y);
            }
        }
    }
}
