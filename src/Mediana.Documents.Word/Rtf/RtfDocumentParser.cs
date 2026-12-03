// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace Mediana.Documents.Word
{
    internal partial class RtfDocumentParser(WordReaderOptions options, CancellationToken token)
    {
        private readonly List<WordBlock> _blocks = [];
        private readonly List<WordInline> _inlines = [];
        private readonly Stack<RtfGroup> _groups = new();
        private readonly Dictionary<int, string> _fonts = [];
        private readonly List<Rgba32> _colors = [];
        private readonly List<byte> _encoded = [];
        private RtfPicture? _picture;
        private int _pictureDepth, _pictureCount;
        private long _pictureBytes;
        private readonly StringBuilder _text = new();
        private RtfGroup _group = new(new(), new(), RtfDestination.Body, -1, 1252, 1);
        private Rgba32 _color = new(0, 0, 0);
        private bool _header;
        private int _fallback, _characters, _defaultFont;
        private WordPageGeometry _geometry = new(612, 792, 90, 90, 72, 72, 36, 36);

        internal WordDocument Parse(ReadOnlySpan<byte> input)
        {
            RtfLexer lexer = new(input);
            bool closed = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                RtfToken item = lexer.Next();
                if (item.Kind == RtfTokenKind.End) { break; }
                if (closed)
                {
                    if (item.Kind != RtfTokenKind.Text || !item.Text.Trim((byte)' ').IsEmpty)
                    { throw new InvalidDataException("Unexpected content after the RTF document group."); }
                    continue;
                }
                switch (item.Kind)
                {
                    case RtfTokenKind.Open:
                        if (_groups.Count >= options.Package.MaximumXmlDepth)
                        { throw new InvalidDataException("RTF exceeds its group depth limit."); }
                        Flush();
                        _fallback = 0;
                        _groups.Push(_group);
                        _group = _group with { Start = true, IgnoreUnknown = false };
                        break;
                    case RtfTokenKind.Close:
                        if (_groups.Count == 0) { throw new InvalidDataException("Unbalanced RTF group."); }
                        Flush();
                        _fallback = 0;
                        if (_picture is not null && _groups.Count == _pictureDepth) { CompletePicture(); }
                        closed = _groups.Count == 1;
                        if (closed && (_inlines.Count != 0 || _blocks.Count == 0)) { Paragraph(); }
                        RtfDestination destination = _group.Destination;
                        _group = _groups.Pop();
                        if (destination == RtfDestination.FontTable && Visible)
                        { _group = _group with { Run = DefaultRun() }; }
                        break;
                    case RtfTokenKind.Text:
                        RequireGroup();
                        Bytes(item.Text);
                        break;
                    case RtfTokenKind.Hex:
                        RequireGroup();
                        Byte((byte)item.Value!.Value);
                        break;
                    case RtfTokenKind.Symbol:
                        RequireGroup();
                        Symbol(item.Value!.Value);
                        break;
                    case RtfTokenKind.Control:
                        RequireGroup();
                        string name = Encoding.ASCII.GetString(item.Text);
                        if (name == "bin")
                        {
                            ReadOnlySpan<byte> binary = lexer.Take(Argument(item.Value));
                            if (_group.Destination == RtfDestination.Picture) { _picture!.Binary(binary); }
                            else if (Visible) { throw new NotSupportedException("Unexpected RTF binary content outside a picture."); }
                        }
                        else { Control(name, item.Value); }
                        break;
                    default: throw new InvalidDataException("Invalid RTF token.");
                }
            }
            if (!_header || !closed || _groups.Count != 0) { throw new InvalidDataException("Incomplete RTF document."); }
            if (_geometry.Width <= _geometry.Left + _geometry.Right || _geometry.Height <= _geometry.Top + _geometry.Bottom)
            { throw new InvalidDataException("RTF page margins leave no printable body."); }
            WordMarginContent empty = new([], [], []);
            return new([new(_blocks.AsReadOnly(), _geometry, empty, empty, WordSectionStart.NextPage, false, false)], []);
        }

        private void RequireGroup()
        {
            if (_groups.Count == 0) { throw new InvalidDataException("RTF content must be inside the document group."); }
        }

        private void Bytes(ReadOnlySpan<byte> bytes)
        {
            foreach (byte value in bytes) { Byte(value); }
        }

        private void Byte(byte value)
        {
            if (_fallback > 0) { _fallback--; return; }
            switch (_group.Destination)
            {
                case RtfDestination.Ignore: return;
                case RtfDestination.Picture: _picture!.HexByte(value); return;
                case RtfDestination.ColorTable when value == ';':
                    _colors.Add(_color);
                    _color = new(0, 0, 0);
                    return;
                case RtfDestination.ColorTable: return;
                case RtfDestination.FontTable when value == ';':
                    DecodeBytes();
                    if (_group.Font >= 0 && _text.Length != 0)
                    { _fonts[_group.Font] = _text.ToString().Trim(); }
                    _text.Clear();
                    return;
                case RtfDestination.FontTable or RtfDestination.Body:
                    if (_encoded.Count >= options.MaximumCharacters - _characters)
                    { throw new InvalidDataException("RTF exceeds MaximumCharacters."); }
                    _encoded.Add(value);
                    if (_group.Start) { _group = _group with { Start = false }; }
                    return;
                default: throw new InvalidDataException("Invalid RTF text destination.");
            }
        }

        private void DecodeBytes()
        {
            if (_encoded.Count == 0) { return; }
            Encoding encoding = CodePagesEncodingProvider.Instance.GetEncoding(_group.CodePage)
                ?? throw new NotSupportedException("Unsupported RTF code page: " + _group.CodePage);
            _text.Append(encoding.GetString(CollectionsMarshal.AsSpan(_encoded)));
            _encoded.Clear();
        }

        private void Flush()
        {
            DecodeBytes();
            if (_text.Length == 0 || _group.Destination != RtfDestination.Body) { return; }
            if (_text.Length > options.MaximumCharacters - _characters) { throw new InvalidDataException("RTF exceeds MaximumCharacters."); }
            _characters += _text.Length;
            _inlines.Add(new WordText(_text.ToString(), _group.Run));
            _text.Clear();
        }

        private void Paragraph()
        {
            Flush();
            if (_blocks.Count >= options.MaximumBlocks) { throw new InvalidDataException("RTF exceeds MaximumBlocks."); }
            _blocks.Add(new WordParagraph(Array.AsReadOnly(_inlines.ToArray()), _group.Paragraph, _group.Run));
            _inlines.Clear();
        }

        private void StartPicture()
        {
            if (!Visible || _picture is not null) { throw new NotSupportedException("Unsupported nested RTF picture."); }
            if (_pictureCount >= options.Package.MaximumParts) { throw new InvalidDataException("RTF exceeds its picture count limit."); }
            _picture = new((int)Math.Min(options.Package.MaximumPartBytes, options.Package.MaximumUncompressedBytes - _pictureBytes));
            _pictureDepth = _groups.Count;
        }

        private void CompletePicture()
        {
            string name = "rtf-image-" + (++_pictureCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
            WordPicture picture = _picture!.Picture(name, _group.Run);
            _inlines.Add(picture);
            _pictureBytes += picture.Encoded.GetValueOrDefault().Length;
            _picture = null;
        }

        private bool Visible => _group.Destination == RtfDestination.Body;

        private void Symbol(int symbol)
        {
            if (_fallback > 0) { _fallback--; return; }
            switch (symbol)
            {
                case '*' when _group.Start: _group = _group with { IgnoreUnknown = true }; break;
                case '{' or '}' or '\\': Byte((byte)symbol); break;
                case '~': Append('\u00a0'); break;
                case '-': Append('\u00ad'); break;
                case '_': Append('\u2011'); break;
            }
        }

        private void Append(char value)
        {
            if (!Visible) { return; }
            DecodeBytes();
            if (_text.Length >= options.MaximumCharacters - _characters) { throw new InvalidDataException("RTF exceeds MaximumCharacters."); }
            _text.Append(value);
        }

        private static int Argument(int? value) => value ?? throw new InvalidDataException("Required RTF numeric argument is missing.");
    }
}
