// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Xml.Linq;

namespace Mediana.Documents.Presentation
{
    internal partial class PresentationRasterizer
    {
        private static IReadOnlyList<PresentationTabStop> TabStops(IReadOnlyList<XElement> styles, XNamespace drawing)
        {
            XElement? list = styles.Select(style => style.Element(drawing + "tabLst")).LastOrDefault(item => item is not null);
            return list is null ? [] : list.Elements(drawing + "tab")
                .Select(item => new PresentationTabStop(PresentationXml.Points(item, "pos"), (string?)item.Attribute("algn") ?? "l"))
                .OrderBy(item => item.Position).ToArray();
        }

        private static double TabAdvance(PresentationTextParagraph paragraph, int index, double position, double left, double scale)
        {
            IReadOnlyList<PresentationTextAtom> atoms = paragraph.Atoms;
            double offset = position - left;
            foreach (PresentationTabStop stop in paragraph.Tabs)
            {
                if (stop.Position <= offset) { continue; }
                if (stop.Alignment == "l") { return stop.Position - offset; }
                double following = 0, beforeDecimal = 0;
                bool decimalSeen = false;
                for (int next = index + 1; next < atoms.Count && !atoms[next].Tab && !atoms[next].Break; next++)
                {
                    PresentationTextAtom atom = atoms[next];
                    decimalSeen |= atom.CodePoint is '.' or ',';
                    following += atom.Advance * scale;
                    if (!decimalSeen) { beforeDecimal = following; }
                }
                double adjustment = stop.Alignment switch
                {
                    "ctr" => following / 2,
                    "r" => following,
                    "dec" => beforeDecimal,
                    _ => throw new InvalidDataException("Invalid presentation tab alignment.")
                };
                return Math.Max(0, stop.Position - offset - adjustment);
            }
            double step = paragraph.DefaultTab;
            return (Math.Floor(offset / step) + 1) * step - offset;
        }
    }
}
