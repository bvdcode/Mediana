// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private void SelectColorSpace(string name, PdfValue resources, bool stroke)
        {
            if (_state.UncoloredGlyph) { return; }
            if (name is not ("DeviceGray" or "DeviceRGB" or "DeviceCMYK" or "Pattern"))
            {
                PdfValue declaration = Get(Get(resources, "ColorSpace"), name);
                if (declaration.Kind == PdfValueKind.Array)
                {
                    PdfAlternateColorSpace tint = ReadAlternateColorSpace(declaration);
                    Span<double> initial = stackalloc double[tint.Inputs];
                    initial.Fill(1);
                    Rgba32 color = TintColor(tint, initial);
                    _state = stroke ? _state with { StrokeSpace = PdfColorSpace.Alternate, StrokeAlternate = tint, Stroke = color }
                        : _state with { FillSpace = PdfColorSpace.Alternate, FillAlternate = tint, Fill = color, FillPattern = null };
                    return;
                }
                if (declaration.Kind != PdfValueKind.Name) { throw new NotSupportedException("Unsupported PDF color space: " + name); }
                name = declaration.Text;
            }
            PdfColorSpace space = name switch
            {
                "DeviceGray" => PdfColorSpace.DeviceGray,
                "DeviceRGB" => PdfColorSpace.DeviceRgb,
                "DeviceCMYK" => PdfColorSpace.DeviceCmyk,
                "Pattern" when !stroke => PdfColorSpace.Pattern,
                _ => throw new NotSupportedException("Unsupported PDF color space: " + name)
            };
            Color(new Rgba32(0, 0, 0), stroke, space);
        }

        private void SetColor(IReadOnlyList<PdfValue> operands, bool stroke, PdfValue resources, System.Numerics.Matrix3x2 patternSpace, int depth)
        {
            if (_state.UncoloredGlyph) { return; }
            PdfColorSpace space = stroke ? _state.StrokeSpace : _state.FillSpace;
            if (space == PdfColorSpace.Pattern)
            {
                if (operands.Count != 1) { throw new InvalidDataException("PDF colored pattern requires a name."); }
                _state = _state with { FillPattern = ReadTilingPattern(resources, Resolve(operands[0]).Name(), patternSpace, depth) };
                return;
            }
            if (space == PdfColorSpace.Alternate)
            {
                PdfAlternateColorSpace tint = (stroke ? _state.StrokeAlternate : _state.FillAlternate)!;
                if (operands.Count != tint.Inputs) { throw new InvalidDataException("Invalid PDF tint component count."); }
                Span<double> components = stackalloc double[tint.Inputs];
                for (int i = 0; i < components.Length; i++) { components[i] = Resolve(operands[i]).Numeric(); }
                Color(TintColor(tint, components), stroke);
                return;
            }
            int expected = space switch
            {
                PdfColorSpace.DeviceGray => 1,
                PdfColorSpace.DeviceRgb => 3,
                PdfColorSpace.DeviceCmyk => 4,
                _ => throw new InvalidDataException("Invalid PDF color space.")
            };
            if (operands.Count != expected) { throw new InvalidDataException("Invalid PDF color component count."); }
            double N(int i) => Resolve(operands[i]).Numeric();
            Rgba32 color = space switch
            {
                PdfColorSpace.DeviceGray => new(Channel(N(0)), Channel(N(0)), Channel(N(0))),
                PdfColorSpace.DeviceRgb => new(Channel(N(0)), Channel(N(1)), Channel(N(2))),
                PdfColorSpace.DeviceCmyk => new(Channel(1 - Math.Min(1, N(0) + N(3))), Channel(1 - Math.Min(1, N(1) + N(3))), Channel(1 - Math.Min(1, N(2) + N(3)))),
                _ => throw new InvalidDataException("Invalid PDF color space.")
            };
            Color(color, stroke);
        }

        private Rgba32 TintColor(PdfAlternateColorSpace tint, ReadOnlySpan<double> components)
        {
            ChargeOperations(tint.EvaluationCost);
            Span<double> values = stackalloc double[tint.Outputs];
            tint.Evaluate(components, values);
            return DeviceColor(tint.Device, values, 255);
        }

        private static Rgba32 DeviceColor(string space, ReadOnlySpan<double> values, byte alpha) => space switch
        {
            "DeviceGray" => new(Channel(values[0]), Channel(values[0]), Channel(values[0]), alpha),
            "DeviceRGB" => new(Channel(values[0]), Channel(values[1]), Channel(values[2]), alpha),
            "DeviceCMYK" => new(Channel(1 - Math.Min(1, values[0] + values[3])), Channel(1 - Math.Min(1, values[1] + values[3])),
                Channel(1 - Math.Min(1, values[2] + values[3])), alpha),
            _ => throw new InvalidDataException("Invalid PDF device color space.")
        };
    }
}
