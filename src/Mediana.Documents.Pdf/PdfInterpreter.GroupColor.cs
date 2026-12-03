// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private PdfBlendSpace GroupColor(PdfValue group, PdfValue resources)
        {
            PdfValue value = Get(group, "CS");
            if (value.Kind == PdfValueKind.Null) { return _groupColor; }

            if (value.Kind == PdfValueKind.Name && value.Text is not ("DeviceGray" or "DeviceRGB" or "DeviceCMYK"))
            {
                PdfValue declaration = Get(Get(resources, "ColorSpace"), value.Text);
                if (declaration.Kind == PdfValueKind.Null)
                { throw new NotSupportedException("Unsupported PDF group blending color space: " + value.Text); }
                value = declaration;
            }
            if (value.Kind == PdfValueKind.Name)
            {
                return value.Text switch
                {
                    "DeviceGray" => PdfBlendSpace.Gray,
                    "DeviceRGB" => PdfBlendSpace.Rgb,
                    "DeviceCMYK" => PreviewGroupSpace(PdfBlendSpace.Cmyk, "CMYK"),
                    _ => throw new NotSupportedException("Unsupported PDF group blending color space: " + value.Text)
                };
            }
            if (value.Kind != PdfValueKind.Array || value.Items.Length != 2)
            { throw new InvalidDataException("Invalid PDF group blending color space array."); }

            string family = Resolve(value.Items[0]).Name();
            switch (family)
            {
                case "CalGray":
                    ValidateCalibration(Resolve(value.Items[1]), rgb: false);
                    return PreviewGroupSpace(PdfBlendSpace.Gray, family);
                case "CalRGB":
                    ValidateCalibration(Resolve(value.Items[1]), rgb: true);
                    return PreviewGroupSpace(PdfBlendSpace.Rgb, family);
                case "ICCBased":
                    return PreviewGroupSpace(IccGroupSpace(value.Items[1]), family);
                default: throw new NotSupportedException("Color space is not supported for PDF group blending: " + family);
            }
        }

        private PdfBlendSpace PreviewGroupSpace(PdfBlendSpace space, string family)
        {
            string warning = family == "CMYK"
                ? "PDF CMYK transparency is composited in the RGB preview color space. Print overprint and separations are not simulated."
                : "PDF " + family + " transparency uses display-space preview compositing.";
            _warnings.Add(warning);
            return space;
        }

        private void ValidateCalibration(PdfValue parameters, bool rgb)
        {
            if (parameters.Kind != PdfValueKind.Dictionary) { throw new InvalidDataException("A calibrated PDF color space requires a dictionary."); }
            double[] white = Numbers(Get(parameters, "WhitePoint"), 3);
            if (white[0] <= 0 || white[1] != 1 || white[2] <= 0)
            { throw new InvalidDataException("Invalid PDF calibrated WhitePoint."); }
            PdfValue black = Get(parameters, "BlackPoint");
            if (black.Kind != PdfValueKind.Null && Numbers(black, 3).Any(value => value < 0))
            { throw new InvalidDataException("Invalid PDF calibrated BlackPoint."); }
            PdfValue gamma = Get(parameters, "Gamma");
            if (gamma.Kind != PdfValueKind.Null && (rgb ? Numbers(gamma, 3).Any(value => value <= 0) : gamma.Numeric() <= 0))
            { throw new InvalidDataException("Invalid PDF calibrated Gamma."); }
            PdfValue matrix = Get(parameters, "Matrix");
            if (rgb && matrix.Kind != PdfValueKind.Null) { _ = Numbers(matrix, 9); }
        }

        private PdfBlendSpace IccGroupSpace(PdfValue reference)
        {
            PdfObject profile = storage.Object(reference, token);
            int components = Get(profile.Value, "N").Integer();
            ReadOnlySpan<byte> bytes = storage.Decode(profile, token).Span;
            if (bytes.Length < 128 || !bytes.Slice(36, 4).SequenceEqual("acsp"u8)
                || BinaryPrimitives.ReadUInt32BigEndian(bytes) > bytes.Length
                || BinaryPrimitives.ReadUInt32BigEndian(bytes) < 128)
            { throw new InvalidDataException("Invalid PDF ICC blending profile header."); }
            ReadOnlySpan<byte> signature = bytes.Slice(16, 4);
            PdfBlendSpace space = components switch
            {
                1 when signature.SequenceEqual("GRAY"u8) => PdfBlendSpace.Gray,
                3 when signature.SequenceEqual("RGB "u8) => PdfBlendSpace.Rgb,
                4 when signature.SequenceEqual("CMYK"u8) => PdfBlendSpace.Cmyk,
                _ => throw new NotSupportedException("Unsupported PDF ICC group blending components.")
            };
            PdfValue range = Get(profile.Value, "Range");
            if (range.Kind != PdfValueKind.Null)
            {
                double[] bounds = Numbers(range, components * 2);
                for (int i = 0; i < bounds.Length; i += 2)
                {
                    if (bounds[i] != 0 || bounds[i + 1] != 1)
                    { throw new NotSupportedException("PDF ICC blending requires component ranges from zero to one."); }
                }
            }
            return space;
        }
    }
}
