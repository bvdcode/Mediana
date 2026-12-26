// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Drawing;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private void ExecuteOperator(ref PdfExecutionContext context, ref PdfSyntax syntax)
        {
            PdfValue value = context.Operator;
            if (context.Glyph && !context.GlyphMetrics && value.Text is not ("d0" or "d1"))
            {
                throw new InvalidDataException("A Type 3 glyph must begin with d0 or d1.");
            }
            switch (value.Text)
            {
                case "d0":
                case "d1":
                    if (!context.Glyph || context.GlyphMetrics) { throw new InvalidDataException("Type 3 metrics outside a glyph header."); }
                    context.Count(value.Text == "d0" ? 2 : 6);
                    if (context.Number(1) != 0) { throw new InvalidDataException("A Type 3 glyph requires a horizontal width."); }
                    for (int i = 0; i < context.Operands.Count; i++) { _ = context.Number(i); }
                    _state = _state with { UncoloredGlyph = _state.UncoloredGlyph || value.Text == "d1" };
                    context.GlyphMetrics = true;
                    break;
                case "q":
                    context.Count(0); if (context.Saved.Count >= storage.Budget.Options.MaximumDepth) { throw new InvalidDataException("Excessive PDF graphics state stack."); }
                    context.Saved.Push(_state); _commands.Add(new StateCommand(true)); break;
                case "Q":
                    context.Count(0); if (!context.Saved.TryPop(out PdfGraphicsState? restore)) { throw new InvalidDataException("Unbalanced PDF graphics state."); }
                    _state = restore; _commands.Add(new StateCommand(false)); break;
                case "cm": context.Count(6); _state = _state with { Transform = new Matrix3x2(context.Float(0), context.Float(1), context.Float(2), context.Float(3), context.Float(4), context.Float(5)) * _state.Transform }; break;
                case "m": context.Count(2); _current = _start = context.Point(0); _path.MoveTo(_current.X, _current.Y); _hasPoint = true; break;
                case "l": context.Count(2); RequirePoint(); _current = context.Point(0); _path.LineTo(_current.X, _current.Y); break;
                case "c": context.Count(6); RequirePoint(); Curve(context.Point(0), context.Point(2), context.Point(4)); break;
                case "v": context.Count(4); RequirePoint(); Curve(_current, context.Point(0), context.Point(2)); break;
                case "y": context.Count(4); RequirePoint(); Curve(context.Point(0), context.Point(2), context.Point(2)); break;
                case "h": context.Count(0); Close(); break;
                case "re":
                    context.Count(4); Vector2 a = context.Point(0), b = Vector2.Transform(new(context.Float(0) + context.Float(2), context.Float(1)), _state.Transform), c = Vector2.Transform(new(context.Float(0) + context.Float(2), context.Float(1) + context.Float(3)), _state.Transform), d = Vector2.Transform(new(context.Float(0), context.Float(1) + context.Float(3)), _state.Transform);
                    _path.MoveTo(a.X, a.Y).LineTo(b.X, b.Y).LineTo(c.X, c.Y).LineTo(d.X, d.Y).Close(); _current = _start = a; _hasPoint = true; break;
                case "W": context.Count(0); _pendingClip = FillRule.NonZero; break;
                case "W*": context.Count(0); _pendingClip = FillRule.EvenOdd; break;
                case "n": context.Count(0); Finish(false, false, FillRule.NonZero); break;
                case "f": case "F": context.Count(0); Finish(true, false, FillRule.NonZero); break;
                case "f*": context.Count(0); Finish(true, false, FillRule.EvenOdd); break;
                case "S": context.Count(0); Finish(false, true, FillRule.NonZero); break;
                case "s": context.Count(0); Close(); Finish(false, true, FillRule.NonZero); break;
                case "B": case "B*": context.Count(0); Finish(true, true, value.Text == "B" ? FillRule.NonZero : FillRule.EvenOdd); break;
                case "b": case "b*": context.Count(0); Close(); Finish(true, true, value.Text == "b" ? FillRule.NonZero : FillRule.EvenOdd); break;
                case "w": context.Count(1); SetLineWidth(context.Float(0)); break;
                case "J": context.Count(1); SetLineCap((int)context.Number(0)); break;
                case "j": context.Count(1); SetLineJoin((int)context.Number(0)); break;
                case "M": context.Count(1); SetMiterLimit(context.Float(0)); break;
                case "d": context.Count(2); float[] dash = context.Owner.Resolve(context.Operands[0]).Items.Select(x => Float(x.Numeric())).ToArray(); if (dash.Any(x => x < 0) || dash.Length > 0 && dash.All(x => x == 0)) { throw new InvalidDataException("Invalid PDF dash array."); } _state = _state with { Pen = _state.Pen with { Dashes = dash, DashOffset = context.Float(1) } }; break;
                case "CS": case "cs": context.Count(1); SelectColorSpace(context.Name(0), context.Resources, value.Text == "CS"); break;
                case "SC": case "sc": case "SCN": case "scn": SetColor(context.Operands, value.Text is "SC" or "SCN", context.Resources, context.PatternSpace, context.Depth); break;
                case "rg": case "RG": context.Count(3); Color(new(Channel(context.Number(0)), Channel(context.Number(1)), Channel(context.Number(2))), value.Text == "RG", PdfColorSpace.DeviceRgb); break;
                case "g": case "G": context.Count(1); Color(new(Channel(context.Number(0)), Channel(context.Number(0)), Channel(context.Number(0))), value.Text == "G", PdfColorSpace.DeviceGray); break;
                case "k": case "K": context.Count(4); Color(new(Channel(1 - Math.Min(1, context.Number(0) + context.Number(3))), Channel(1 - Math.Min(1, context.Number(1) + context.Number(3))), Channel(1 - Math.Min(1, context.Number(2) + context.Number(3)))), value.Text == "K", PdfColorSpace.DeviceCmyk); break;
                case "sh": context.Count(1); Shading(context.Name(0), context.Resources); break;
                case "gs": context.Count(1); ExtState(Get(Get(context.Resources, "ExtGState"), context.Name(0)), context.Resources, context.Depth); break;
                case "Do": context.Count(1); XObject(context.Name(0), context.Resources, context.Depth); break;
                case "BT": context.Count(0); if (_inText) { throw new InvalidDataException("Nested PDF text object."); } _inText = true; _text = _textLine = Matrix3x2.Identity; break;
                case "ET": context.Count(0); RequireText(); _inText = false; if (_hasTextClip) { _commands.Add(new ClipCommand(_textClip, FillRule.NonZero)); _hasTextClip = false; _textClip = new(); } break;
                case "Tf": context.Count(2); _state = _state with { Font = ReadFont(Get(Get(context.Resources, "Font"), context.Name(0))), FontSize = context.Float(1) }; break;
                case "Tm": context.Count(6); RequireText(); _text = _textLine = new(context.Float(0), context.Float(1), context.Float(2), context.Float(3), context.Float(4), context.Float(5)); break;
                case "Td": case "TD": context.Count(2); RequireText(); if (value.Text == "TD") { _state = _state with { Leading = -context.Float(1) }; } MoveText(context.Float(0), context.Float(1)); break;
                case "T*": context.Count(0); RequireText(); MoveText(0, -_state.Leading); break;
                case "Tc": context.Count(1); _state = _state with { CharacterSpace = context.Float(0) }; break;
                case "Tw": context.Count(1); _state = _state with { WordSpace = context.Float(0) }; break;
                case "Tz": context.Count(1); _state = _state with { HorizontalScale = context.Float(0) / 100 }; break;
                case "TL": context.Count(1); _state = _state with { Leading = context.Float(0) }; break;
                case "Ts": context.Count(1); _state = _state with { Rise = context.Float(0) }; break;
                case "Tr": context.Count(1); int mode = context.Owner.Resolve(context.Operands[0]).Integer(); if (mode is < 0 or > 7) { throw new InvalidDataException("Invalid PDF text mode."); } _state = _state with { TextMode = mode }; break;
                case "Tj": context.Count(1); Show(context.Owner.Resolve(context.Operands[0]), context.Depth); break;
                case "TJ": context.Count(1); RequireText(); foreach (PdfValue part in context.Owner.Resolve(context.Operands[0]).Items) { if (part.Kind == PdfValueKind.Number) { Advance(-Float(part.Number) * _state.FontSize * _state.HorizontalScale / 1000); } else { Show(part, context.Depth); } } break;
                case "'": context.Count(1); MoveText(0, -_state.Leading); Show(context.Owner.Resolve(context.Operands[0]), context.Depth); break;
                case "\"": context.Count(3); _state = _state with { WordSpace = context.Float(0), CharacterSpace = context.Float(1) }; MoveText(0, -_state.Leading); Show(context.Owner.Resolve(context.Operands[2]), context.Depth); break;
                case "BMC": context.Count(1); BeginMarkedContent(context.Visibility, context.Name(0), PdfValue.Null, context.Resources); break;
                case "BDC": context.Count(2); BeginMarkedContent(context.Visibility, context.Name(0), context.Owner.Resolve(context.Operands[1]), context.Resources); break;
                case "EMC":
                    context.Count(0);
                    if (!context.Visibility.TryPop(out bool visible)) { throw new InvalidDataException("Unbalanced PDF marked content."); }
                    _contentVisible = visible;
                    break;
                case "MP": context.Count(1); _ = context.Name(0); break;
                case "DP": context.Count(2); _ = context.Name(0); break;
                case "BX": context.Count(0); context.Compatibility++; break;
                case "EX": context.Count(0); if (--context.Compatibility < 0) { throw new InvalidDataException("Unbalanced PDF compatibility section."); } break;
                case "ri": context.Count(1); _unsupported.Add("Rendering intent: " + context.Name(0)); break;
                case "i": context.Count(1); break;
                case "BI":
                    context.Count(0);
                    PdfObject? inline = PdfInlineImage.Read(syntax, storage, context.Resources, _contentVisible, token);
                    if (inline is not null) { PaintImage(inline, "inline image"); }
                    break;
                case "ID" or "EI": throw new InvalidDataException("Unexpected PDF inline image operator.");
                default: if (context.Compatibility == 0) { _unsupported.Add("Content operator: " + value.Text); } break;
            }
        }

        private ref struct PdfExecutionContext
        {
            internal readonly PdfInterpreter Owner;
            internal readonly PdfValue Resources;
            internal readonly int Depth;
            internal readonly bool Glyph;
            internal readonly Matrix3x2 PatternSpace;
            internal readonly List<PdfValue> Operands;
            internal readonly Stack<PdfGraphicsState> Saved;
            internal readonly Stack<bool> Visibility;
            internal PdfValue Operator;
            internal int Compatibility;
            internal bool GlyphMetrics;

            internal PdfExecutionContext(PdfInterpreter owner, PdfValue resources, int depth, bool glyph, Matrix3x2 patternSpace)
            {
                Owner = owner;
                Resources = resources;
                Depth = depth;
                Glyph = glyph;
                PatternSpace = patternSpace;
                Operands = [];
                Saved = [];
                Visibility = [];
                Operator = PdfValue.Null;
            }

            internal double Number(int index) => Owner.Resolve(Operands[index]).Numeric();
            internal float Float(int index) => PdfInterpreter.Float(Number(index));
            internal string Name(int index) => Owner.Resolve(Operands[index]).Name();
            internal Vector2 Point(int index) => Vector2.Transform(new(Float(index), Float(index + 1)), Owner._state.Transform);
            internal void Count(int expected)
            {
                if (Operands.Count != expected) { throw new InvalidDataException("Invalid operand count for PDF operator " + Operator.Text); }
            }
        }
    }
}
