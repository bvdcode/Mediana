// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;
namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private readonly Dictionary<(PdfValue Shading, PdfValue Resources, byte Alpha), Rgba32[]> _shadingColors = [];

        private void Shading(string name, PdfValue resources)
        {
            if (!_contentVisible) { return; }
            if (_state.UncoloredGlyph) { throw new InvalidDataException("An uncolored Type 3 glyph cannot paint shading."); }
            PdfValue shading = Get(Get(resources, "Shading"), name);
            int type = Get(shading, "ShadingType").Integer();
            if (type is not (2 or 3)) { throw new NotSupportedException("Unsupported PDF shading type: " + type); }
            PdfValue declaration = Get(shading, "ColorSpace");
            if (declaration.Kind == PdfValueKind.Name && declaration.Text is not ("DeviceGray" or "DeviceRGB" or "DeviceCMYK"))
            {
                PdfValue resource = Get(Get(resources, "ColorSpace"), declaration.Text);
                if (resource.Kind != PdfValueKind.Null) { declaration = resource; }
            }
            PdfAlternateColorSpace? tint = declaration.Kind == PdfValueKind.Array ? ReadAlternateColorSpace(declaration) : null;
            string space = tint?.Device ?? declaration.Name();
            int components = tint?.Inputs ?? DeviceComponents(space);
            double[] coordinates = Numbers(Get(shading, "Coords"), type == 2 ? 4 : 6);
            foreach (double coordinate in coordinates) { _ = Float(coordinate); }
            if (type == 3 && (coordinates[2] < 0 || coordinates[5] < 0)) { throw new InvalidDataException("Negative PDF shading radius."); }
            double[] domain = shading.Get("Domain").Kind == PdfValueKind.Null ? [0, 1] : Numbers(Get(shading, "Domain"), 2);
            if (domain[0] >= domain[1]) { throw new InvalidDataException("Invalid PDF shading domain."); }
            bool start = false, end = false;
            PdfValue extend = Get(shading, "Extend");
            if (extend.Kind != PdfValueKind.Null)
            {
                if (extend.Kind != PdfValueKind.Array || extend.Items.Length != 2 || extend.Items.Any(item => item.Kind != PdfValueKind.Boolean))
                { throw new InvalidDataException("Invalid PDF shading extension flags."); }
                start = extend.Items[0].Number != 0;
                end = extend.Items[1].Number != 0;
            }
            PdfFunction function = ReadFunction(shading.Get("Function"));
            if (function.OutputCount != components) { throw new InvalidDataException("PDF shading function does not match its color space."); }
            byte alpha = Channel(_state.FillAlpha);
            if (!_shadingColors.TryGetValue((shading, resources, alpha), out Rgba32[]? colors))
            {
                const int deviceSamples = 2049, tintSamples = 257;
                int count = tint is null ? deviceSamples : tintSamples;
                ChargeOperations(checked(count * (function.EvaluationCost + (tint?.EvaluationCost ?? 0))));
                colors = new Rgba32[count];
                Span<double> values = stackalloc double[components];
                Span<double> alternate = stackalloc double[tint?.Outputs ?? 0];
                for (int i = 0; i < colors.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    function.Evaluate(domain[0] + ((domain[1] - domain[0]) * i / (colors.Length - 1)), values);
                    if (tint is not null) { tint.Evaluate(values, alternate); }
                    ReadOnlySpan<double> channels = tint is null ? values : alternate;
                    colors[i] = DeviceColor(space, channels, alpha);
                }
                _shadingColors.Add((shading, resources, alpha), colors);
            }
            VectorPath? bounds = null;
            if (Get(shading, "BBox").Kind != PdfValueKind.Null)
            {
                double[] box = PdfDocument.Box(Get(shading, "BBox"));
                bounds = new VectorPath().Rectangle(Float(box[0]), Float(box[1]), Float(box[2] - box[0]), Float(box[3] - box[1]));
            }
            AddPaint(new ShadingCommand(type == 3, coordinates, start, end, colors, _state.Transform, bounds, _state.Blend));
        }

        private static int DeviceComponents(string name) => name switch
        {
            "DeviceGray" => 1,
            "DeviceRGB" => 3,
            "DeviceCMYK" => 4,
            _ => throw new NotSupportedException("Unsupported PDF shading color space: " + name)
        };

        private PdfAlternateColorSpace ReadAlternateColorSpace(PdfValue declaration)
        {
            if (declaration.Kind != PdfValueKind.Array || declaration.Items.Length < 4)
            { throw new NotSupportedException("Unsupported PDF color-space array."); }
            string kind = Resolve(declaration.Items[0]).Name();
            string alternate = Resolve(declaration.Items[2]).Name();
            int outputs = DeviceComponents(alternate);
            PdfValue transform = Resolve(declaration.Items[3]);
            if (kind == "Separation" && Get(transform, "FunctionType").Integer() != 4)
            {
                _ = Resolve(declaration.Items[1]).Name();
                PdfFunction tint = ReadFunction(declaration.Items[3]);
                if (tint.OutputCount != outputs) { throw new InvalidDataException("PDF tint function does not match its alternate color space."); }
                return new(alternate, 1, outputs, tint, null);
            }
            PdfValue colorants = Resolve(declaration.Items[1]);
            int inputs = kind switch
            {
                "Separation" when colorants.Kind == PdfValueKind.Name => 1,
                "DeviceN" when colorants.Kind == PdfValueKind.Array && colorants.Items.Length is >= 1 and <= 4
                    && colorants.Items.All(item => Resolve(item).Kind == PdfValueKind.Name) => colorants.Items.Length,
                _ => throw new NotSupportedException("Unsupported PDF alternate color space.")
            };
            if (Get(transform, "FunctionType").Integer() != 4)
            { throw new NotSupportedException("Unsupported PDF multidimensional tint function type."); }
            PdfObject program = storage.Object(declaration.Items[3], token);
            return new(alternate, inputs, outputs, null, new PdfTintCalculator(storage.Decode(program, token).Span,
                Numbers(Get(transform, "Domain"), inputs * 2), Numbers(Get(transform, "Range"), outputs * 2)));
        }
    }
}
