// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Drawing;
using Mediana.Core.Memory;
namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter(PdfStorage storage, PdfOptionalContent optionalContent, CancellationToken token, double? samplesPerPoint = null)
    {
        private readonly List<IPdfDrawCommand> _commands = [];
        private readonly MediaBufferAllocator _imageAllocator = (storage.Budget.Options.ImageAllocator
            ?? new(storage.Budget.Options.MaximumImageBytes)).CreateScope(storage.Budget.Options.MaximumImageBytes);
        private readonly HashSet<string> _unsupported = new(StringComparer.Ordinal);
        private readonly HashSet<string> _warnings = new(StringComparer.Ordinal);
        private readonly List<PdfImage> _images = [];
        private readonly HashSet<PdfObject> _forms = [];
        private readonly Dictionary<(PdfObject Object, int Reduction, int TargetWidth, int TargetHeight), PdfImage> _decodedImages = [];
        private PdfGraphicsState _state = new();
        private VectorPath _path = new();
        private Vector2 _current;
        private Vector2 _start;
        private bool _hasPoint;
        private FillRule? _pendingClip;
        private int _operations;
        private long _imageBytes;
        private Matrix3x2 _text = Matrix3x2.Identity;
        private Matrix3x2 _textLine = Matrix3x2.Identity;
        private bool _inText;
        private VectorPath _textClip = new();
        private bool _hasTextClip;
        private PdfValue _pageResources = PdfValue.Null;
        internal PdfPage Interpret(PdfPageSource page)
        {
            bool completed = false;
            try
            {
                PdfPage result = InterpretPage(page);
                completed = true;
                return result;
            }
            finally
            {
                if (!completed) { foreach (PdfImage image in _images) { image.Dispose(); } }
            }
        }

        private PdfPage InterpretPage(PdfPageSource page)
        {
            _state = _state with { Transform = page.Transform };
            _pageResources = page.Resources;
            PdfValue annotations = Get(page.Dictionary, "Annots");
            if (annotations.Kind is not (PdfValueKind.Null or PdfValueKind.Array)) { throw new InvalidDataException("PDF annotations must be an array."); }
            PageGroup(Get(page.Dictionary, "Group"), page.Resources);
            ReadOnlyMemory<byte> contents = page.Contents ?? PdfPageContents.Read(storage, page.Dictionary.Get("Contents"), token);
            if (!contents.IsEmpty)
            {
                _commands.Add(new StateCommand(true));
                Execute(contents, page.Resources, 0);
                _commands.Add(new StateCommand(false));
                if (InGrayGroup)
                {
                    GroupCommand gray = new(_commands.ToArray(), 1, ColorBlendMode.Normal, true, false, true);
                    _commands.Clear();
                    _commands.Add(gray);
                }
            }
            _groupColor = PdfBlendSpace.Rgb;
            _state = new PdfGraphicsState { Transform = page.Transform };
            Annotations(annotations.Items);
            return new(page.Info, _commands, _unsupported, _images, _warnings);
        }
        private PdfValue Resolve(PdfValue value) => storage.Resolve(value, token);
        private PdfValue Get(PdfValue value, string key) => Resolve(value.Get(key));
        private static float Float(double value) => PdfTransform.Coordinate(value);
        private Matrix3x2 Matrix(PdfValue value) => PdfTransform.Read(storage, value, token);
        private void Execute(ReadOnlyMemory<byte> bytes, PdfValue resources, int depth, bool glyph = false)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (depth >= storage.Budget.Options.MaximumDepth) { throw new InvalidDataException("Excessive PDF Form nesting."); }
            PdfSyntax syntax = new(bytes, storage.Budget, token);
            Matrix3x2 patternSpace = _state.Transform;
            List<PdfValue> operands = [];
            Stack<PdfGraphicsState> saved = [];
            int compatibility = 0;
            Stack<bool> visibility = [];
            bool glyphMetrics = false;
            while (true)
            {
                syntax.Skip(); if (syntax.Position == bytes.Length) { break; }
                PdfValue value = syntax.Read();
                if (value.Kind != PdfValueKind.Keyword)
                { operands.Add(value); continue; }
                if (++_operations > storage.Budget.Options.MaximumOperations) { throw new InvalidDataException("PDF page exceeds its operation limit."); }
                double N(int i) => Resolve(operands[i]).Numeric();
                float F(int i) => Float(N(i));
                string Name(int i) => Resolve(operands[i]).Name();
                void Count(int expected) { if (operands.Count != expected) { throw new InvalidDataException("Invalid operand count for PDF operator " + value.Text); } }
                Vector2 Point(int i) => Vector2.Transform(new(F(i), F(i + 1)), _state.Transform);
                if (glyph && !glyphMetrics && value.Text is not ("d0" or "d1"))
                {
                    throw new InvalidDataException("A Type 3 glyph must begin with d0 or d1.");
                }
                switch (value.Text)
                {
                    case "d0":
                    case "d1":
                        if (!glyph || glyphMetrics) { throw new InvalidDataException("Type 3 metrics outside a glyph header."); }
                        Count(value.Text == "d0" ? 2 : 6);
                        if (N(1) != 0) { throw new InvalidDataException("A Type 3 glyph requires a horizontal width."); }
                        for (int i = 0; i < operands.Count; i++) { _ = N(i); }
                        _state = _state with { UncoloredGlyph = _state.UncoloredGlyph || value.Text == "d1" };
                        glyphMetrics = true;
                        break;
                    case "q":
                        Count(0); if (saved.Count >= storage.Budget.Options.MaximumDepth) { throw new InvalidDataException("Excessive PDF graphics state stack."); }
                        saved.Push(_state); _commands.Add(new StateCommand(true)); break;
                    case "Q":
                        Count(0); if (!saved.TryPop(out PdfGraphicsState? restore)) { throw new InvalidDataException("Unbalanced PDF graphics state."); }
                        _state = restore; _commands.Add(new StateCommand(false)); break;
                    case "cm": Count(6); _state = _state with { Transform = new Matrix3x2(F(0), F(1), F(2), F(3), F(4), F(5)) * _state.Transform }; break;
                    case "m": Count(2); _current = _start = Point(0); _path.MoveTo(_current.X, _current.Y); _hasPoint = true; break;
                    case "l": Count(2); RequirePoint(); _current = Point(0); _path.LineTo(_current.X, _current.Y); break;
                    case "c": Count(6); RequirePoint(); Curve(Point(0), Point(2), Point(4)); break;
                    case "v": Count(4); RequirePoint(); Curve(_current, Point(0), Point(2)); break;
                    case "y": Count(4); RequirePoint(); Curve(Point(0), Point(2), Point(2)); break;
                    case "h": Count(0); Close(); break;
                    case "re":
                        Count(4); Vector2 a = Point(0), b = Vector2.Transform(new(F(0) + F(2), F(1)), _state.Transform), c = Vector2.Transform(new(F(0) + F(2), F(1) + F(3)), _state.Transform), d = Vector2.Transform(new(F(0), F(1) + F(3)), _state.Transform);
                        _path.MoveTo(a.X, a.Y).LineTo(b.X, b.Y).LineTo(c.X, c.Y).LineTo(d.X, d.Y).Close(); _current = _start = a; _hasPoint = true; break;
                    case "W": Count(0); _pendingClip = FillRule.NonZero; break;
                    case "W*": Count(0); _pendingClip = FillRule.EvenOdd; break;
                    case "n": Count(0); Finish(false, false, FillRule.NonZero); break;
                    case "f": case "F": Count(0); Finish(true, false, FillRule.NonZero); break;
                    case "f*": Count(0); Finish(true, false, FillRule.EvenOdd); break;
                    case "S": Count(0); Finish(false, true, FillRule.NonZero); break;
                    case "s": Count(0); Close(); Finish(false, true, FillRule.NonZero); break;
                    case "B": case "B*": Count(0); Finish(true, true, value.Text == "B" ? FillRule.NonZero : FillRule.EvenOdd); break;
                    case "b": case "b*": Count(0); Close(); Finish(true, true, value.Text == "b" ? FillRule.NonZero : FillRule.EvenOdd); break;
                    case "w": Count(1); SetLineWidth(F(0)); break;
                    case "J": Count(1); SetLineCap((int)N(0)); break;
                    case "j": Count(1); SetLineJoin((int)N(0)); break;
                    case "M": Count(1); SetMiterLimit(F(0)); break;
                    case "d": Count(2); float[] dash = Resolve(operands[0]).Items.Select(x => Float(x.Numeric())).ToArray(); if (dash.Any(x => x < 0) || dash.Length > 0 && dash.All(x => x == 0)) { throw new InvalidDataException("Invalid PDF dash array."); } _state = _state with { Pen = _state.Pen with { Dashes = dash, DashOffset = F(1) } }; break;
                    case "CS": case "cs": Count(1); SelectColorSpace(Name(0), resources, value.Text == "CS"); break;
                    case "SC": case "sc": case "SCN": case "scn": SetColor(operands, value.Text is "SC" or "SCN", resources, patternSpace, depth); break;
                    case "rg": case "RG": Count(3); Color(new(Channel(N(0)), Channel(N(1)), Channel(N(2))), value.Text == "RG", PdfColorSpace.DeviceRgb); break;
                    case "g": case "G": Count(1); Color(new(Channel(N(0)), Channel(N(0)), Channel(N(0))), value.Text == "G", PdfColorSpace.DeviceGray); break;
                    case "k": case "K": Count(4); Color(new(Channel(1 - Math.Min(1, N(0) + N(3))), Channel(1 - Math.Min(1, N(1) + N(3))), Channel(1 - Math.Min(1, N(2) + N(3)))), value.Text == "K", PdfColorSpace.DeviceCmyk); break;
                    case "sh": Count(1); Shading(Name(0), resources); break;
                    case "gs": Count(1); ExtState(Get(Get(resources, "ExtGState"), Name(0)), resources, depth); break;
                    case "Do": Count(1); XObject(Name(0), resources, depth); break;
                    case "BT": Count(0); if (_inText) { throw new InvalidDataException("Nested PDF text object."); } _inText = true; _text = _textLine = Matrix3x2.Identity; break;
                    case "ET": Count(0); RequireText(); _inText = false; if (_hasTextClip) { _commands.Add(new ClipCommand(_textClip, FillRule.NonZero)); _hasTextClip = false; _textClip = new(); } break;
                    case "Tf": Count(2); _state = _state with { Font = ReadFont(Get(Get(resources, "Font"), Name(0))), FontSize = F(1) }; break;
                    case "Tm": Count(6); RequireText(); _text = _textLine = new(F(0), F(1), F(2), F(3), F(4), F(5)); break;
                    case "Td": case "TD": Count(2); RequireText(); if (value.Text == "TD") { _state = _state with { Leading = -F(1) }; } MoveText(F(0), F(1)); break;
                    case "T*": Count(0); RequireText(); MoveText(0, -_state.Leading); break;
                    case "Tc": Count(1); _state = _state with { CharacterSpace = F(0) }; break;
                    case "Tw": Count(1); _state = _state with { WordSpace = F(0) }; break;
                    case "Tz": Count(1); _state = _state with { HorizontalScale = F(0) / 100 }; break;
                    case "TL": Count(1); _state = _state with { Leading = F(0) }; break;
                    case "Ts": Count(1); _state = _state with { Rise = F(0) }; break;
                    case "Tr": Count(1); int mode = Resolve(operands[0]).Integer(); if (mode is < 0 or > 7) { throw new InvalidDataException("Invalid PDF text mode."); } _state = _state with { TextMode = mode }; break;
                    case "Tj": Count(1); Show(Resolve(operands[0]), depth); break;
                    case "TJ": Count(1); RequireText(); foreach (PdfValue part in Resolve(operands[0]).Items) { if (part.Kind == PdfValueKind.Number) { Advance(-Float(part.Number) * _state.FontSize * _state.HorizontalScale / 1000); } else { Show(part, depth); } } break;
                    case "'": Count(1); MoveText(0, -_state.Leading); Show(Resolve(operands[0]), depth); break;
                    case "\"": Count(3); _state = _state with { WordSpace = F(0), CharacterSpace = F(1) }; MoveText(0, -_state.Leading); Show(Resolve(operands[2]), depth); break;
                    case "BMC": Count(1); BeginMarkedContent(visibility, Name(0), PdfValue.Null, resources); break;
                    case "BDC": Count(2); BeginMarkedContent(visibility, Name(0), Resolve(operands[1]), resources); break;
                    case "EMC":
                        Count(0);
                        if (!visibility.TryPop(out bool visible)) { throw new InvalidDataException("Unbalanced PDF marked content."); }
                        _contentVisible = visible;
                        break;
                    case "MP": Count(1); _ = Name(0); break;
                    case "DP": Count(2); _ = Name(0); break;
                    case "BX": Count(0); compatibility++; break;
                    case "EX": Count(0); if (--compatibility < 0) { throw new InvalidDataException("Unbalanced PDF compatibility section."); } break;
                    case "ri": Count(1); _unsupported.Add("Rendering intent: " + Name(0)); break;
                    case "i": Count(1); break;
                    case "BI":
                        Count(0);
                        PdfObject? inline = PdfInlineImage.Read(syntax, storage, resources, _contentVisible, token);
                        if (inline is not null) { PaintImage(inline, "inline image"); }
                        break;
                    case "ID" or "EI": throw new InvalidDataException("Unexpected PDF inline image operator.");
                    default: if (compatibility == 0) { _unsupported.Add("Content operator: " + value.Text); } break;
                }
                operands.Clear();
            }
            if (operands.Count != 0 || saved.Count != 0 || visibility.Count != 0 || compatibility != 0 || _inText || glyph && !glyphMetrics) { throw new InvalidDataException("Unbalanced PDF content stream."); }
        }
        private void RequirePoint() { if (!_hasPoint) { throw new InvalidDataException("PDF path has no current point."); } }
        private void Close() { RequirePoint(); _path.Close(); _current = _start; }
        private void Curve(Vector2 a, Vector2 b, Vector2 end) { _path.CubicTo(a.X, a.Y, b.X, b.Y, end.X, end.Y); _current = end; }
        private void Finish(bool fill, bool stroke, FillRule rule)
        {
            if (fill) { PaintFill(_path, rule); }
            if (stroke) { AddPaint(new StrokeCommand(_path, _state.Stroke with { A = Channel(_state.StrokeAlpha) }, _state.Pen, _state.Transform, _state.Blend)); }
            if (_pendingClip is FillRule clip) { _commands.Add(new ClipCommand(_path, clip)); }
            _path = new(); _hasPoint = false; _pendingClip = null;
        }
        private void PaintFill(VectorPath path, FillRule rule)
        {
            if (_state.FillSpace == PdfColorSpace.Pattern)
            {
                PdfTilingPattern pattern = _state.FillPattern ?? throw new InvalidDataException("PDF fill pattern is missing.");
                AddPaint(new TilingFillCommand(path, rule, pattern, _state.FillAlpha, _state.Blend));
            }
            else { AddPaint(new FillCommand(path, _state.Fill with { A = Channel(_state.FillAlpha) }, rule, _state.Blend)); }
        }
        private void Color(Rgba32 value, bool stroke, PdfColorSpace? space = null)
        {
            if (!_state.UncoloredGlyph)
            {
                _state = stroke ? _state with { Stroke = value, StrokeSpace = space ?? _state.StrokeSpace, StrokeAlternate = space is null ? _state.StrokeAlternate : null }
                    : _state with { Fill = value, FillSpace = space ?? _state.FillSpace, FillAlternate = space is null ? _state.FillAlternate : null, FillPattern = null };
            }
        }
        private static byte Channel(double value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
        private void ExtState(PdfValue state, PdfValue resources, int depth)
        {
            if (state.Kind != PdfValueKind.Dictionary) { throw new InvalidDataException("Missing PDF extended graphics state."); }
            foreach ((string key, PdfValue raw) in state.Entries)
            {
                PdfValue value = Resolve(raw);
                switch (key)
                {
                    case "Type": break;
                    case "AIS":
                    case "TK":
                    case "OP":
                    case "op":
                    case "SA":
                        if (value.Kind != PdfValueKind.Boolean) { throw new InvalidDataException("Invalid PDF graphics-state flag: " + key); }
                        if ((key == "AIS" && value.Number != 0) || (key == "TK" && value.Number == 0))
                        { _unsupported.Add("Extended graphics state: " + key); }
                        if (key is "OP" or "op" && value.Number != 0)
                        { _warnings.Add("PDF overprint is omitted in the RGB preview."); }
                        break;
                    case "OPM":
                        if (value.Integer() is not (0 or 1)) { throw new InvalidDataException("Invalid PDF overprint mode."); }
                        break;
                    case "LW": SetLineWidth(Float(value.Numeric())); break;
                    case "LC": SetLineCap(value.Integer()); break;
                    case "LJ": SetLineJoin(value.Integer()); break;
                    case "ML": SetMiterLimit(Float(value.Numeric())); break;
                    case "ca": _state = _state with { FillAlpha = Math.Clamp(Float(value.Numeric()), 0, 1) }; break;
                    case "CA": _state = _state with { StrokeAlpha = Math.Clamp(Float(value.Numeric()), 0, 1) }; break;
                    case "BM":
                        if (value.Kind == PdfValueKind.Array) { _unsupported.Add("Blend mode preference array"); break; }
                        ColorBlendMode blend = Blend(value.Name());
                        if (InGrayGroup && blend != ColorBlendMode.Normal) { _unsupported.Add("Non-normal blend in a grayscale group"); }
                        _state = _state with { Blend = blend }; break;
                    case "SMask":
                        _state = _state with { SoftMask = ReadSoftMask(value, resources, depth) };
                        break;
                    default: _unsupported.Add("Extended graphics state: " + key); break;
                }
            }
        }
        private void SetLineWidth(float width)
        {
            if (width < 0) { throw new InvalidDataException("Negative PDF line width."); }
            _state = _state with { Pen = _state.Pen with { Width = width } };
        }
        private void SetLineCap(int cap)
        {
            StrokeCap value = cap switch
            {
                0 => StrokeCap.Butt,
                1 => StrokeCap.Round,
                2 => StrokeCap.Square,
                _ => throw new InvalidDataException("Invalid PDF line cap.")
            };
            _state = _state with { Pen = _state.Pen with { Cap = value } };
        }
        private void SetLineJoin(int join)
        {
            StrokeJoin value = join switch
            {
                0 => StrokeJoin.Miter,
                1 => StrokeJoin.Round,
                2 => StrokeJoin.Bevel,
                _ => throw new InvalidDataException("Invalid PDF line join.")
            };
            _state = _state with { Pen = _state.Pen with { Join = value } };
        }
        private void SetMiterLimit(float limit)
        {
            if (limit < 1) { throw new InvalidDataException("Invalid PDF miter limit."); }
            _state = _state with { Pen = _state.Pen with { MiterLimit = limit } };
        }
        private static ColorBlendMode Blend(string name) => name switch
        {
            "Normal" or "Compatible" => ColorBlendMode.Normal,
            "Multiply" => ColorBlendMode.Multiply,
            "Screen" => ColorBlendMode.Screen,
            "Overlay" => ColorBlendMode.Overlay,
            "Darken" => ColorBlendMode.Darken,
            "Lighten" => ColorBlendMode.Lighten,
            "ColorDodge" => ColorBlendMode.ColorDodge,
            "ColorBurn" => ColorBlendMode.ColorBurn,
            "HardLight" => ColorBlendMode.HardLight,
            "SoftLight" => ColorBlendMode.SoftLight,
            "Difference" => ColorBlendMode.Difference,
            "Exclusion" => ColorBlendMode.Exclusion,
            "Hue" => ColorBlendMode.Hue,
            "Saturation" => ColorBlendMode.Saturation,
            "Color" => ColorBlendMode.Color,
            "Luminosity" => ColorBlendMode.Luminosity,
            _ => throw new NotSupportedException("Unsupported PDF blend mode: " + name)
        };
        private void XObject(string name, PdfValue resources, int depth)
        {
            if (!_contentVisible) { return; }
            PdfValue reference = Get(resources, "XObject").Get(name);
            PdfObject obj = storage.Object(reference, token);
            PdfValue membership = Get(obj.Value, "OC");
            if (membership.Kind != PdfValueKind.Null && !optionalContent.IsVisible(membership, token, ref _operations)) { return; }
            string subtype = Get(obj.Value, "Subtype").Name();
            if (subtype == "Image")
            {
                PaintImage(obj, name);
            }
            else if (subtype == "Form")
            {
                Matrix3x2 transform = _state.Transform;
                if (obj.Value.Get("Matrix").Kind != PdfValueKind.Null) { transform = Matrix(obj.Value.Get("Matrix")) * transform; }
                PaintForm(obj, resources, transform, depth);
            }
            else { throw new NotSupportedException("Unsupported PDF XObject subtype: " + subtype); }
        }
        private void PaintImage(PdfObject obj, string name)
        {
            if (_state.UncoloredGlyph && Get(obj.Value, "ImageMask").Number == 0)
            { throw new InvalidDataException("An uncolored Type 3 glyph may contain only image masks."); }
            PdfImage image = Image(obj, name, 0);
            Matrix3x2 placement = new Matrix3x2(1f / image.Width, 0, 0, -1f / image.Height, 0, 1) * _state.Transform;
            AddPaint(new ImageCommand(image.Frame, placement, _state.FillAlpha, _state.Blend));
        }

        private void PaintForm(PdfObject obj, PdfValue resources, Matrix3x2 transform, int depth)
        {
            if (!_forms.Add(obj)) { throw new InvalidDataException("Recursive PDF Form XObject."); }
            try
            {
                PdfValue local = obj.Value.Get("Resources").Kind == PdfValueKind.Null ? resources : Get(obj.Value, "Resources");
                PdfValue group = Get(obj.Value, "Group");
                if (group.Kind == PdfValueKind.Null)
                { ExecuteNested(obj, local, transform, depth + 1, boundingBox: Get(obj.Value, "BBox")); }
                else
                { AddPaint(CaptureGroup(obj, local, transform, depth, group)); }
            }
            finally
            {
                _forms.Remove(obj);
            }
        }
    }
}
