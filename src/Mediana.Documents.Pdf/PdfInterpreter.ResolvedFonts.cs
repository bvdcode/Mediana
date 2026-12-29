// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing.Fonts;
using Mediana.Drawing;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private long _fontProgramBytes;
        private readonly TextRenderer _textResources = new(storage.Budget.Options.Text);
        private readonly HashSet<TrueTypeFont> _resolvedFaces = [];

        private PdfFont? CreateResolvedFont(PdfValue source, PdfValue dictionary, bool composite, bool embeddedFallback = false)
        {
            PdfValue unicode = source.Get("ToUnicode");
            string name = Get(source, "BaseFont").Name();
            string fontLabel = embeddedFallback ? "Embedded PDF font" : "PDF font";
            if (composite && unicode.Kind == PdfValueKind.Null)
            {
                _warnings.Add(fontLabel + " '" + name + "' has no ToUnicode map; using its character codes.");
            }
            FontRequest request = ExternalFontRequest(name);
            TrueTypeFont? face = _textResources.ResolveFont(request, token);
            if (face is null) { return null; }
            ChargeResolvedFont(face);
            PdfUnicodeMap? characters = unicode.Kind == PdfValueKind.Null ? null
                : PdfUnicodeMap.Read(storage, unicode, composite, token, ChargeOperations, message => _warnings.Add(message), allowRecoveredRanges: true);
            Dictionary<int, int> glyphs = [];
            Dictionary<int, TrueTypeFont> glyphFaces = [];
            HashSet<TrueTypeFont> substitutedFaces = [];
            PdfGlyphMetrics metrics;
            if (composite)
            {
                metrics = PdfGlyphMetrics.ReadComposite(storage, dictionary, token, ChargeOperations);
                ChargeOperations(characters?.Count ?? 0);
            }
            else
            {
                PdfValue encoding = Get(dictionary, "Encoding");
                string baseName = encoding.Kind == PdfValueKind.Name ? encoding.Name() : Get(encoding, "BaseEncoding").Text;
                if (baseName is not ("" or "StandardEncoding" or "WinAnsiEncoding"))
                {
                    _warnings.Add(fontLabel + " '" + name + "' uses unsupported encoding '" + baseName + "'; using WinAnsiEncoding.");
                    baseName = "WinAnsiEncoding";
                }
                bool dingbats = name == "ZapfDingbats" && baseName.Length == 0;
                for (int code = 0; code < 256; code++)
                {
                    int scalar = characters is not null && characters.TryGetScalar(code, out int mapped) ? mapped
                        : dingbats ? PdfDingbatEncoding.Scalars[code]
                        : baseName == "WinAnsiEncoding" ? WinAnsi(code)
                        : code switch { 39 => 0x2019, 96 => 0x2018, >= 32 and <= 126 => code, _ => -1 };
                    glyphs[code] = scalar == 0 ? -1 : ResolveGlyph(code, scalar);
                }
                int current = -1;
                foreach (PdfValue difference in Get(encoding, "Differences").Items)
                {
                    if (difference.Kind == PdfValueKind.Number) { current = difference.Integer(); continue; }
                    if ((uint)current > 255) { throw new InvalidDataException("Invalid PDF encoding Differences."); }
                    string glyphName = difference.Name();
                    if (characters is null || !characters.TryGetScalar(current, out _))
                    {
                        glyphFaces.Remove(current);
                        int scalar = glyphName == ".notdef" ? 0 : GlyphCode(glyphName);
                        glyphs[current] = scalar > 0 ? ResolveGlyph(current, scalar) : ResolveGlyph(current, 0xFFFD);
                    }
                    current++;
                }
                if (dictionary.Get("Widths").Kind == PdfValueKind.Null && StandardFont(name))
                {
                    Dictionary<int, double> widths = [];
                    foreach ((int code, int glyph) in glyphs)
                    {
                        TrueTypeFont selected = glyphFaces.GetValueOrDefault(code, face);
                        if (glyph >= 0) { widths[code] = selected.Advance(glyph) * 1000 / selected.Units; }
                    }
                    metrics = new(widths, 0, false);
                    _warnings.Add(fontLabel + " '" + name + "' uses the supplied font's advance metrics.");
                }
                else { metrics = PdfGlyphMetrics.ReadSimple(storage, dictionary, token); }
            }
            if (!embeddedFallback)
            {
                _warnings.Add(fontLabel + " '" + name + "' uses a caller-supplied font program.");
            }
            return new PdfOutlineFont(face, glyphs, metrics)
            {
                GlyphFaces = glyphFaces,
                GlyphResolver = composite ? ResolveComposite : null
            };

            (TrueTypeFont Face, int Glyph) ResolveComposite(int code)
            {
                if (!glyphs.TryGetValue(code, out int glyph))
                {
                    int scalar = characters is not null && characters.TryGetScalar(code, out int mapped) ? mapped : code;
                    glyph = ResolveGlyph(code, scalar);
                    glyphs.Add(code, glyph);
                }
                return (glyphFaces.GetValueOrDefault(code, face), glyph);
            }
            int ResolveGlyph(int code, int scalar)
            {
                if (scalar < 0) { return -1; }
                (TrueTypeFont selected, int glyph) = _textResources.ResolveGlyph(request, scalar, token);
                ChargeResolvedFont(selected);
                if (!ReferenceEquals(selected, face))
                {
                    glyphFaces[code] = selected;
                    if (substitutedFaces.Add(selected))
                    { _warnings.Add("PDF font '" + name + "' uses '" + selected.ReadFaceInfo()?.Family + "' for missing characters."); }
                }
                return glyph == 0 ? -1 : glyph;
            }
        }

        private void ChargeResolvedFont(TrueTypeFont face)
        {
            if (!_resolvedFaces.Add(face)) { return; }
            if (face.Program.Length > storage.Budget.Options.MaximumDecodedBytes - _fontProgramBytes)
            { throw new InvalidDataException("PDF page font programs exceed the decoded byte limit."); }
            _fontProgramBytes += face.Program.Length;
        }

        private static FontRequest ExternalFontRequest(string name)
        {
            if (name.Length > 7 && name[6] == '+' && name.AsSpan(0, 6).IndexOfAnyExceptInRange('A', 'Z') < 0) { name = name[7..]; }
            string[] suffixes = ["BoldItalic", "BoldOblique", "Bold", "Italic", "Oblique", "Regular", "Roman"];
            foreach (string suffix in suffixes)
            {
                if (name.EndsWith("-" + suffix, StringComparison.Ordinal))
                {
                    return new(name[..^(suffix.Length + 1)], suffix.StartsWith("Bold", StringComparison.Ordinal), suffix.EndsWith("Italic", StringComparison.Ordinal) || suffix.EndsWith("Oblique", StringComparison.Ordinal));
                }
            }
            return new(name);
        }

        private static bool StandardFont(string name) => name is "Helvetica" or "Helvetica-Bold" or "Helvetica-Oblique"
            or "Helvetica-BoldOblique" or "Times-Roman" or "Times-Bold" or "Times-Italic" or "Times-BoldItalic"
            or "Courier" or "Courier-Bold" or "Courier-Oblique" or "Courier-BoldOblique" or "ZapfDingbats";
    }
}
