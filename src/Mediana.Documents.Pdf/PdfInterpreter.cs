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
            PdfExecutionContext context = new(this, resources, depth, glyph, _state.Transform);
            while (true)
            {
                syntax.Skip(); if (syntax.Position == bytes.Length) { break; }
                PdfValue value = syntax.Read();
                if (value.Kind != PdfValueKind.Keyword)
                { context.Operands.Add(value); continue; }
                if (++_operations > storage.Budget.Options.MaximumOperations) { throw new InvalidDataException("PDF page exceeds its operation limit."); }
                context.Operator = value;
                ExecuteOperator(ref context, ref syntax);
                context.Operands.Clear();
            }
            if (context.Operands.Count != 0 || context.Saved.Count != 0 || context.Visibility.Count != 0 ||
                context.Compatibility != 0 || _inText || glyph && !context.GlyphMetrics)
            {
                throw new InvalidDataException("Unbalanced PDF content stream.");
            }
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
