// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Text;

namespace Mediana.Documents.Word
{
    internal class WordTextAtoms(WordFonts fonts, CancellationToken token, WordAnchorLayout anchors)
    {
        internal List<WordAtom> Build(IReadOnlyList<WordInline> content, WordAtom mark, out List<WordAnchorPaint>? paragraphAnchors)
        {
            paragraphAnchors = null;
            List<WordAtom> atoms = [];
            for (int index = 0; index < content.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                WordInline inline = content[index];
                if (inline is WordText) { Text(content, ref index, atoms); continue; }
                if (inline.Format.Hidden) { continue; }
                switch (inline)
                {
                    case WordAnchoredDrawing drawing:
                        WordAnchorPaint anchor = anchors.Layout(drawing);
                        if (drawing.VerticalOrigin == "paragraph") { (paragraphAnchors ??= []).Add(anchor); }
                        else { atoms.Add(new(drawing.Format, null, 0, 0, 0, 0, Anchor: anchor)); }
                        break;
                    case WordMath equation:
                        (IReadOnlyList<WordPaint> paint, double width, double ascent, double descent) = new WordMathLayout(fonts, token).Layout(equation);
                        atoms.Add(new(equation.Format, null, 0, width, ascent, descent, InlinePaint: paint));
                        break;
                    case WordDrawing drawing:
                        atoms.Add(new(drawing.Format, null, 0, drawing.Width, drawing.Height, 0,
                            InlinePaint: [new WordGroupPaint(drawing.Paint, 0, -drawing.Height)]));
                        break;
                    case WordPicture picture:
                        atoms.Add(new(picture.Format, null, 0, picture.Width, picture.Height, 0, Picture: picture));
                        break;
                    case WordFootnoteReference reference:
                        bool first = true;
                        foreach (Rune character in reference.Note.Label.EnumerateRunes())
                        {
                            atoms.Add(fonts.Character(reference.Format, character) with
                            { Footnote = first ? reference.Note : null, ClusterContinuation = !first });
                            first = false;
                        }
                        break;
                    case WordTab tab: atoms.Add(fonts.Mark(tab.Format) with { Tab = true, BreakAfter = true }); break;
                    case WordBreak next: atoms.Add(mark with { LineBreak = true, PageBreak = next.Page }); break;
                    default: throw new NotSupportedException("Unsupported Word inline layout.");
                }
            }
            return atoms;
        }

        private void Text(IReadOnlyList<WordInline> content, ref int index, List<WordAtom> atoms)
        {
            if ((index + 1 == content.Count || content[index + 1] is not WordText) && content[index] is WordText single)
            {
                if (!single.Format.Hidden && single.Text.Length != 0) { Elements(single.Text, [(single.Text.Length, single.Format)], atoms); }
                return;
            }
            StringBuilder builder = new();
            List<(int End, WordRunFormat Format)> runs = [];
            while (index < content.Count && content[index] is WordText text)
            {
                if (!text.Format.Hidden && text.Text.Length != 0)
                {
                    builder.Append(text.Text);
                    runs.Add((builder.Length, text.Format));
                }
                index++;
            }
            index--;
            Elements(builder.ToString(), runs, atoms);
        }

        private void Elements(string value, IReadOnlyList<(int End, WordRunFormat Format)> runs, List<WordAtom> atoms)
        {
            int run = 0;
            for (int offset = 0; offset < value.Length;)
            {
                token.ThrowIfCancellationRequested();
                while (offset >= runs[run].End) { run++; }
                int length = StringInfo.GetNextTextElementLength(value.AsSpan(offset));
                ReadOnlySpan<char> element = value.AsSpan(offset, length);
                if (fonts.Graphic(runs[run].Format, element) is WordAtom graphic) { atoms.Add(graphic); }
                else
                {
                    int start = atoms.Count, characterOffset = offset;
                    foreach (Rune character in element.EnumerateRunes())
                    {
                        while (characterOffset >= runs[run].End) { run++; }
                        characterOffset += character.Utf16SequenceLength;
                        if (character.Value is 0x00ad or 0xfe0e or 0xfe0f or 0x200d) { continue; }
                        atoms.Add(fonts.Character(runs[run].Format, character) with { ClusterContinuation = atoms.Count > start });
                    }
                    for (int atom = start; atom < atoms.Count - 1; atom++) { atoms[atom] = atoms[atom] with { BreakAfter = false }; }
                }
                offset += length;
            }
        }
    }
}
