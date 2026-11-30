// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing.Fonts;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private PdfFont? CreateCffFont(PdfValue dictionary, PdfValue descriptor, bool composite)
        {
            PdfValue reference = descriptor.Get("FontFile3");
            if (reference.Kind == PdfValueKind.Null) { return null; }
            PdfObject program = storage.Object(reference, token);
            if (Get(program.Value, "Subtype").Text != (composite ? "CIDFontType0C" : "Type1C")) { return null; }
            CffFont font = new(storage.Decode(program, token), null, PdfCffFont.Units);
            if (font.IsCid != composite) { throw new InvalidDataException("PDF CFF subtype does not match its glyph organization."); }
            if (composite)
            {
                (Dictionary<int, double> widths, double defaultWidth) = CompositeWidths(dictionary);
                return new PdfCffFont(font, null, widths, defaultWidth, true);
            }
            PdfValue encoding = Get(dictionary, "Encoding");
            string name = encoding.Kind == PdfValueKind.Name ? encoding.Text : Get(encoding, "BaseEncoding").Text;
            if (name is not ("" or "StandardEncoding" or "WinAnsiEncoding" or "MacRomanEncoding")) { return null; }
            int[] glyphs = new int[256];
            for (int code = 0; code < glyphs.Length; code++)
            {
                glyphs[code] = name switch
                {
                    "" => font.EncodedGlyph(code),
                    "StandardEncoding" => font.NamedGlyph(CffFont.StandardGlyphName(code)),
                    "WinAnsiEncoding" => font.NamedGlyph(PdfLatinGlyphNames.WinAnsi[code]),
                    "MacRomanEncoding" => font.NamedGlyph(PdfLatinGlyphNames.MacRoman[code]),
                    _ => throw new InvalidDataException("Invalid PDF CFF encoding.")
                };
            }
            int current = -1;
            foreach (PdfValue difference in Get(encoding, "Differences").Items)
            {
                if (difference.Kind == PdfValueKind.Number) { current = difference.Integer(); continue; }
                if ((uint)current >= glyphs.Length) { throw new InvalidDataException("Invalid PDF encoding Differences."); }
                glyphs[current++] = font.NamedGlyph(difference.Name());
            }
            PdfValue missing = Get(descriptor, "MissingWidth");
            return new PdfCffFont(font, glyphs, SimpleWidths(dictionary), missing.Kind == PdfValueKind.Null ? 0 : missing.Numeric(), false);
        }
    }
}
