// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Word
{
    internal partial class RtfDocumentParser
    {
        private void Control(string name, int? argument)
        {
            if (_fallback > 0) { _fallback--; return; }
            if (!_header)
            {
                if (_groups.Count != 1 || name != "rtf" || argument != 1) { throw new InvalidDataException("Invalid RTF version marker."); }
                _header = true;
                _group = _group with { Start = false };
                return;
            }
            if (_group.Start)
            {
                RtfDestination? destination = name switch
                {
                    "fonttbl" => RtfDestination.FontTable,
                    "colortbl" => RtfDestination.ColorTable,
                    "pict" => RtfDestination.Picture,
                    "stylesheet" or "info" or "generator" or "fldinst" or "filetbl" or "listtable" or "listoverridetable"
                        or "revtbl" or "rsidtbl" or "datastore" or "themedata" or "colorschememapping" => RtfDestination.Ignore,
                    "fldrslt" => RtfDestination.Body,
                    _ => null
                };
                if (_group.Destination == RtfDestination.Ignore) { return; }
                if (destination is not null || _group.IgnoreUnknown)
                {
                    Flush();
                    if (destination == RtfDestination.Picture) { StartPicture(); }
                    _group = _group with { Destination = destination ?? RtfDestination.Ignore, Start = false };
                    return;
                }
                _group = _group with { Start = false };
            }
            if (_group.Destination == RtfDestination.Ignore) { return; }
            if (_group.Destination == RtfDestination.Picture) { _picture!.Control(name, argument); return; }
            if (_group.Destination == RtfDestination.FontTable)
            {
                if (name == "f")
                {
                    DecodeBytes();
                    _text.Clear();
                    _group = _group with { Font = Argument(argument) };
                }
                else if (name == "cpg") { DecodeBytes(); _group = _group with { CodePage = Argument(argument) }; }
                return;
            }
            if (_group.Destination == RtfDestination.ColorTable)
            {
                _color = name switch
                {
                    "red" => _color with { R = Channel(argument) },
                    "green" => _color with { G = Channel(argument) },
                    "blue" => _color with { B = Channel(argument) },
                    _ => _color
                };
                return;
            }
            if (name == "u")
            {
                int code = Argument(argument);
                if (code is < short.MinValue or > ushort.MaxValue) { throw new InvalidDataException("Invalid RTF Unicode code unit."); }
                Append(unchecked((char)code));
                _fallback = _group.UnicodeFallback;
                return;
            }

            Flush();
            bool on = argument != 0;
            WordRunFormat run = _group.Run;
            WordParagraphFormat paragraph = _group.Paragraph;
            switch (name)
            {
                case "ansi": _group = _group with { CodePage = 1252 }; return;
                case "mac": _group = _group with { CodePage = 10000 }; return;
                case "pc": _group = _group with { CodePage = 437 }; return;
                case "pca": _group = _group with { CodePage = 850 }; return;
                case "ansicpg": _group = _group with { CodePage = Argument(argument) }; return;
                case "deff": _defaultFont = Argument(argument); return;
                case "uc":
                    int count = Argument(argument);
                    if (count is < 0 or > 32767) { throw new InvalidDataException("Invalid RTF Unicode fallback length."); }
                    _group = _group with { UnicodeFallback = count };
                    return;
                case "b": run = run with { Bold = on }; break;
                case "i": run = run with { Italic = on }; break;
                case "ul": run = run with { Underline = on }; break;
                case "ulnone": run = run with { Underline = false }; break;
                case "strike": run = run with { Strike = on }; break;
                case "scaps": run = run with { SmallCaps = on }; break;
                case "v": run = run with { Hidden = on }; break;
                case "super": run = run with { Baseline = .33 }; break;
                case "sub": run = run with { Baseline = -.2 }; break;
                case "nosupersub": run = run with { Baseline = 0 }; break;
                case "fs": run = run with { Size = WordFormatReader.Positive(Argument(argument) / 2d) }; break;
                case "f": run = run with { Family = Font(Argument(argument)) }; break;
                case "cf": run = run with { Color = TextColor(Argument(argument)) }; break;
                case "highlight": run = run with { Shading = argument == 0 ? null : TextColor(Argument(argument)) }; break;
                case "plain": run = DefaultRun(); break;
                case "s" when argument > 0: throw new NotSupportedException("RTF paragraph styles are not supported.");
                case "cs" when argument is not (null or 0): throw new NotSupportedException("RTF character styles are not supported.");
                case "pard": paragraph = new(); break;
                case "ql": paragraph = paragraph with { Alignment = WordAlignment.Left }; break;
                case "qc": paragraph = paragraph with { Alignment = WordAlignment.Center }; break;
                case "qr": paragraph = paragraph with { Alignment = WordAlignment.Right }; break;
                case "qj": paragraph = paragraph with { Alignment = WordAlignment.Justify }; break;
                case "li": paragraph = paragraph with { Left = Twips(argument) }; break;
                case "ri": paragraph = paragraph with { Right = Twips(argument) }; break;
                case "fi": paragraph = paragraph with { FirstLine = Twips(argument) }; break;
                case "sb": paragraph = paragraph with { Before = Math.Max(0, Twips(argument)) }; break;
                case "sa": paragraph = paragraph with { After = Math.Max(0, Twips(argument)) }; break;
                case "sl" when argument is not (null or 0):
                    paragraph = paragraph with { Line = Math.Abs(Twips(argument)), LineRule = argument < 0 ? WordLineRule.Exact : WordLineRule.AtLeast };
                    break;
                case "slmult" when on: paragraph = paragraph with { Line = paragraph.Line / 12, LineRule = WordLineRule.Multiple }; break;
                case "keep": paragraph = paragraph with { KeepLines = on }; break;
                case "keepn": paragraph = paragraph with { KeepNext = on }; break;
                case "pagebb": paragraph = paragraph with { PageBreakBefore = on }; break;
                case "paperw" or "pgwsxn": _geometry = _geometry with { Width = WordFormatReader.Positive(Twips(argument)) }; return;
                case "paperh" or "pghsxn": _geometry = _geometry with { Height = WordFormatReader.Positive(Twips(argument)) }; return;
                case "margl" or "marglsxn": _geometry = _geometry with { Left = Nonnegative(argument) }; return;
                case "margr" or "margrsxn": _geometry = _geometry with { Right = Nonnegative(argument) }; return;
                case "margt" or "margtsxn": _geometry = _geometry with { Top = Nonnegative(argument) }; return;
                case "margb" or "margbsxn": _geometry = _geometry with { Bottom = Nonnegative(argument) }; return;
                case "par": Paragraph(); return;
                case "tab": _inlines.Add(new WordTab(run)); return;
                case "line": _inlines.Add(new WordBreak(false, run)); return;
                case "page": _inlines.Add(new WordBreak(true, run)); return;
                case "emdash": Append('\u2014'); return;
                case "endash": Append('\u2013'); return;
                case "bullet": Append('\u2022'); return;
                case "lquote": Append('\u2018'); return;
                case "rquote": Append('\u2019'); return;
                case "ldblquote": Append('\u201c'); return;
                case "rdblquote": Append('\u201d'); return;
                case "sect" or "pict" or "shp" or "object" or "footnote" or "header" or "headerf" or "headerl" or "headerr"
                    or "footer" or "footerf" or "footerl" or "footerr" or "trowd" or "intbl" or "ls":
                    throw new NotSupportedException("Unsupported visible RTF content: " + name);
            }
            _group = _group with { Run = run, Paragraph = paragraph };
        }

        private WordRunFormat DefaultRun() => _fonts.TryGetValue(_defaultFont, out string? name) ? new() { Family = name } : new();
        private string Font(int index) => _fonts.TryGetValue(index, out string? name) ? name : throw new InvalidDataException("RTF font index is undefined.");
        private Rgba32 TextColor(int index) => index == 0 ? new(0, 0, 0) : (uint)index < (uint)_colors.Count ? _colors[index]
            : throw new InvalidDataException("RTF color index is undefined.");
        private static byte Channel(int? value) => Argument(value) is >= 0 and <= 255 ? (byte)value!.Value
            : throw new InvalidDataException("Invalid RTF color channel.");
        private static double Twips(int? value) => Argument(value) / 20d;
        private static double Nonnegative(int? value) => Twips(value) is double result && result >= 0 ? result
            : throw new InvalidDataException("Invalid negative RTF margin.");
    }
}
