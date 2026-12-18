// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;
namespace Mediana.Documents.Pdf
{
    /// <summary>Unicode mappings without opening embedded font programs.</summary>
    internal class PdfTextFont
    {
        private readonly Dictionary<int, string?> _characters = [];
        private readonly PdfUnicodeMap? _unicode;
        private readonly PdfGlyphMetrics _metrics;
        internal PdfTextFont(PdfStorage storage, PdfValue source, PdfGlyphMetrics metrics, CancellationToken token, Action<int> charge, Action<string>? warning)
        {
            PdfValue Get(PdfValue value, string name) => storage.Resolve(value.Get(name), token);
            _metrics = metrics;
            PdfValue unicode = source.Get("ToUnicode");
            if (unicode.Kind != PdfValueKind.Null)
            { _unicode = PdfUnicodeMap.Read(storage, unicode, metrics.Composite, token, charge, warning ?? (_ => { })); }
            if (metrics.Composite)
            {
                if (unicode.Kind == PdfValueKind.Null) { throw new NotSupportedException("Composite PDF text requires a ToUnicode mapping or ActualText."); }
            }
            else
            {
                PdfValue encoding = Get(source, "Encoding");
                string name = encoding.Kind == PdfValueKind.Name ? encoding.Text : Get(encoding, "BaseEncoding").Text;
                string fontName = Get(source, "BaseFont").Text;
                if (unicode.Kind == PdfValueKind.Null && name == "" && (fontName.Contains("Symbol", StringComparison.Ordinal) || fontName.Contains("ZapfDingbats", StringComparison.Ordinal)))
                { throw new NotSupportedException("Symbolic PDF text requires an explicit Unicode mapping."); }
                HashSet<int> mapped = [];
                for (int code = 0; code < 256; code++)
                {
                    if (_unicode is not null && _unicode.TryGetValue(code, out string? explicitValue))
                    { _characters.Add(code, explicitValue); mapped.Add(code); continue; }
                    string? value = name switch
                    {
                        "WinAnsiEncoding" => char.ConvertFromUtf32(PdfCharacterNames.WinAnsi(code)),
                        "MacRomanEncoding" => CodePagesEncodingProvider.Instance.GetEncoding(10000)!.GetString(new[] { (byte)code }),
                        "" or "StandardEncoding" => Standard(code),
                        _ when unicode.Kind != PdfValueKind.Null => null,
                        _ => throw new NotSupportedException("Unsupported PDF text encoding: " + name)
                    };
                    if (value is not null) { _characters.Add(code, value); }
                }
                int current = -1;
                foreach (PdfValue raw in Get(encoding, "Differences").Items)
                {
                    PdfValue difference = storage.Resolve(raw, token);
                    if (difference.Kind == PdfValueKind.Number) { current = difference.Integer(); continue; }
                    if ((uint)current > 255) { throw new InvalidDataException("Invalid PDF Differences index."); }
                    if (!mapped.Contains(current))
                    {
                        int scalar = PdfCharacterNames.GlyphCode(difference.Name());
                        _characters.Remove(current);
                        if (scalar >= 0 && Rune.IsValid(scalar)) { _characters[current] = char.ConvertFromUtf32(scalar); }
                    }
                    current++;
                }
            }
        }
        internal string Decode(byte[] bytes)
        {
            StringBuilder text = new();
            for (int i = 0; i < bytes.Length;)
            {
                int code = _metrics.ReadCode(bytes, ref i);
                bool mapped = _metrics.Composite ? _unicode!.TryGetValue(code, out string? value) : _characters.TryGetValue(code, out value);
                if (!mapped || value is null) { throw new NotSupportedException("PDF character has no Unicode mapping: " + code); }
                text.Append(value);
            }
            return text.ToString();
        }
        private static string? Standard(int code) => code switch
        {
            39 => "’",
            96 => "‘",
            >= 32 and <= 126 => char.ConvertFromUtf32(code),
            161 => "¡",
            162 => "¢",
            163 => "£",
            164 => "⁄",
            165 => "¥",
            166 => "ƒ",
            167 => "§",
            168 => "¤",
            169 => "'",
            170 => "“",
            171 => "«",
            172 => "‹",
            173 => "›",
            174 => "ﬁ",
            175 => "ﬂ",
            177 => "–",
            178 => "†",
            179 => "‡",
            180 => "·",
            182 => "¶",
            183 => "•",
            184 => "‚",
            185 => "„",
            186 => "”",
            187 => "»",
            188 => "…",
            189 => "‰",
            191 => "¿",
            193 => "`",
            194 => "´",
            195 => "ˆ",
            196 => "˜",
            197 => "¯",
            198 => "˘",
            199 => "˙",
            200 => "¨",
            202 => "˚",
            203 => "¸",
            205 => "˝",
            206 => "˛",
            207 => "ˇ",
            208 => "—",
            225 => "Æ",
            227 => "ª",
            232 => "Ł",
            233 => "Ø",
            234 => "Œ",
            235 => "º",
            241 => "æ",
            245 => "ı",
            248 => "ł",
            249 => "ø",
            250 => "œ",
            251 => "ß",
            _ => null
        };
    }
}
