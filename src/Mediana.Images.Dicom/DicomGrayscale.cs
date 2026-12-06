// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Images.Dicom
{
    internal readonly record struct DicomGrayscale(DicomWindowFunction Function, double Slope, double Intercept,
        double Center, double Width, bool Inverted)
    {
        public static DicomGrayscale Create(DicomImage image)
        {
            if (image.HasModalityLut || image.HasFunctionalGroups || image.HasPresentationLut)
            {
                throw new NotSupportedException("DICOM preview does not support modality or presentation LUT sequences or functional groups.");
            }
            if ((image.RescaleSlope is null) != (image.RescaleIntercept is null) || image.RescaleSlope == 0)
            {
                throw new InvalidDataException("DICOM rescale slope and intercept must be paired with a nonzero slope.");
            }

            bool inverted = image.PresentationShape switch
            {
                null => image.PhotometricInterpretation == "MONOCHROME1",
                "IDENTITY" => false,
                "INVERSE" => true,
                _ => throw new NotSupportedException("Unsupported DICOM presentation LUT shape.")
            };
            double slope = image.RescaleSlope ?? 1;
            double intercept = image.RescaleIntercept ?? 0;
            int minimum = image.MinimumSample;
            int maximum = image.Mask + minimum;
            double first = minimum * slope + intercept, last = maximum * slope + intercept;
            double range = Math.Abs(last - first);
            if (!double.IsFinite(first) || !double.IsFinite(range) || range <= 0)
            {
                throw new InvalidDataException("DICOM rescale produces an invalid display input range.");
            }

            if (image.WindowCenter is double center && image.WindowWidth is double width)
            {
                return image.WindowFunction switch
                {
                    null or "LINEAR" when width >= 1 => new(DicomWindowFunction.Linear, slope, intercept, center - 0.5, width - 1, inverted),
                    "LINEAR_EXACT" when width > 0 => new(DicomWindowFunction.LinearExact, slope, intercept, center, width, inverted),
                    "SIGMOID" when width > 0 => new(DicomWindowFunction.Sigmoid, slope, intercept, center, width, inverted),
                    null or "LINEAR" or "LINEAR_EXACT" or "SIGMOID" => throw new InvalidDataException("Invalid DICOM window width."),
                    _ => throw new NotSupportedException("Unsupported DICOM window function.")
                };
            }

            if ((image.WindowCenter is null) != (image.WindowWidth is null))
            {
                throw new InvalidDataException("DICOM window center and width must be paired.");
            }
            if (image.HasVoiLut) { throw new NotSupportedException("DICOM preview requires window center and width when a VOI LUT is declared."); }
            return new(DicomWindowFunction.Identity, slope, intercept, Math.Min(first, last), range, inverted);
        }

        public uint Pixel(int sample)
        {
            double value = sample * Slope + Intercept;
            double level = Function switch
            {
                DicomWindowFunction.Identity => (value - Center) / Width,
                DicomWindowFunction.Linear when Width == 0 => value > Center ? 1 : 0,
                DicomWindowFunction.Linear or DicomWindowFunction.LinearExact => (value - Center) / Width + 0.5,
                DicomWindowFunction.Sigmoid => 1 / (1 + Math.Exp(-4 * ((value - Center) / Width))),
                _ => throw new InvalidOperationException("Invalid DICOM window mapping.")
            };
            uint gray = (uint)(Math.Clamp(Inverted ? 1 - level : level, 0, 1) * 255 + 0.5);
            return 0xff000000U | (gray * 0x010101U);
        }
    }
}
