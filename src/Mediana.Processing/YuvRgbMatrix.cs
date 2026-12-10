// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal readonly record struct YuvRgbMatrix(double RedWeight, double BlueWeight, double LumaOffset,
        double LumaScale, double ChromaScale, double ChromaOffset) : IYuvDecodeMatrix
    {
        public static bool ProducesLinearRgb => false;

        private MatrixCoefficients SpecialMatrix { get; init; }
        private int MaximumRgbCode { get; init; }
        private bool ReversibleYCgCo { get; init; }

        public static YuvRgbMatrix Create(MatrixCoefficients matrix, ColorRange range, int bitDepth = 8) =>
            Create(matrix, range, bitDepth, bitDepth);

        private static YuvRgbMatrix Create(MatrixCoefficients matrix, ColorRange range, int lumaBitDepth, int chromaBitDepth)
        {
            // Rec. ITU-T H.264, Table E-5 and equations E-35 through E-40.
            (double red, double blue) = matrix switch
            {
                MatrixCoefficients.Bt601 => (0.299, 0.114),
                MatrixCoefficients.Bt709 => (0.2126, 0.0722),
                MatrixCoefficients.Fcc => (0.30, 0.11),
                MatrixCoefficients.Smpte240M => (0.212, 0.087),
                MatrixCoefficients.Bt2020NonConstant => (0.2627, 0.0593),
                MatrixCoefficients.Unspecified or MatrixCoefficients.Rgb or MatrixCoefficients.YCgCo or
                    MatrixCoefficients.Bt2020Constant or MatrixCoefficients.Smpte2085 or
                    MatrixCoefficients.ChromaticityNonConstant or MatrixCoefficients.ChromaticityConstant or
                    MatrixCoefficients.ICtCp or MatrixCoefficients.IptC2 or MatrixCoefficients.YCgCoRe or
                    MatrixCoefficients.YCgCoRo => throw new NotSupportedException("This YCbCr matrix is unspecified or not supported."),
                _ => throw new ArgumentOutOfRangeException(nameof(matrix))
            };
            return CreateScaled(red, blue, range, lumaBitDepth, chromaBitDepth);
        }

        public static YuvRgbMatrix CreateForDecoding(VideoColorInfo color, int bitDepth = 8) =>
            CreateForDecoding(color, bitDepth, bitDepth);

        public static YuvRgbMatrix CreateForDecoding(VideoColorInfo color, int lumaBitDepth, int chromaBitDepth)
        {
            ArgumentNullException.ThrowIfNull(color);
            return color.Matrix switch
            {
                MatrixCoefficients.YCgCo or MatrixCoefficients.YCgCoRe or MatrixCoefficients.YCgCoRo =>
                    CreateYCgCo(color.Matrix, color.Range, lumaBitDepth, chromaBitDepth),
                MatrixCoefficients.Smpte2085 => CreateScaled(0, 0, color.Range, lumaBitDepth, chromaBitDepth) with { SpecialMatrix = color.Matrix },
                MatrixCoefficients.ChromaticityNonConstant => CreateChromaticityDerived(color, lumaBitDepth, chromaBitDepth),
                MatrixCoefficients.Bt601 or MatrixCoefficients.Bt709 or MatrixCoefficients.Fcc or MatrixCoefficients.Smpte240M or
                    MatrixCoefficients.Bt2020NonConstant => Create(color.Matrix, color.Range, lumaBitDepth, chromaBitDepth),
                MatrixCoefficients.Unspecified or MatrixCoefficients.Rgb or MatrixCoefficients.Bt2020Constant or
                    MatrixCoefficients.ChromaticityConstant or MatrixCoefficients.ICtCp or MatrixCoefficients.IptC2 =>
                    throw new NotSupportedException($"The {color.Matrix} matrix is unavailable for this conversion."),
                _ => throw new ArgumentOutOfRangeException(nameof(color), "Invalid source matrix coefficients.")
            };
        }

        private static YuvRgbMatrix CreateChromaticityDerived(VideoColorInfo color, int lumaBitDepth, int chromaBitDepth)
        {
            // The Y row of the unadapted RGB-to-XYZ matrix gives H.273 equations 39 and 40.
            (double red, _, double blue) = RgbPrimariesTransform.GetLumaWeights(color.Primaries);
            return CreateScaled(red, blue, color.Range, lumaBitDepth, chromaBitDepth);
        }

        private static YuvRgbMatrix CreateYCgCo(MatrixCoefficients matrix, ColorRange range, int bitDepth, int chromaBitDepth)
        {
            bool reversible = matrix == MatrixCoefficients.YCgCo && chromaBitDepth == bitDepth + 1;
            if (bitDepth != chromaBitDepth && !reversible)
            {
                throw new NotSupportedException($"{matrix} cannot reconstruct RGB at the specified luma and chroma precisions.");
            }
            ArgumentOutOfRangeException.ThrowIfLessThan(bitDepth, 8);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(bitDepth, 16);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(chromaBitDepth, 16);
            int extraBits = matrix switch
            {
                MatrixCoefficients.YCgCo => 0,
                MatrixCoefficients.YCgCoRe => 2,
                MatrixCoefficients.YCgCoRo => 1,
                _ => throw new ArgumentOutOfRangeException(nameof(matrix))
            };
            int rgbBitDepth = bitDepth - extraBits;
            int maximumRgbCode = (1 << rgbBitDepth) - 1;
            int chromaCenter = 1 << (chromaBitDepth - 1);
            YuvRgbMatrix scaling = range switch
            {
                ColorRange.Full => new(0, 0, 0, maximumRgbCode, maximumRgbCode, chromaCenter),
                ColorRange.Limited when rgbBitDepth >= 8 => CreateScaled(0, 0, range, rgbBitDepth, rgbBitDepth),
                ColorRange.Limited => throw new NotSupportedException($"Limited-range {matrix} requires at least eight decoded RGB bits."),
                ColorRange.Unspecified => throw new NotSupportedException("YCbCr conversion requires an explicit color range."),
                _ => throw new ArgumentOutOfRangeException(nameof(range))
            };
            return scaling with { SpecialMatrix = matrix, ChromaOffset = chromaCenter, MaximumRgbCode = maximumRgbCode, ReversibleYCgCo = reversible };
        }

        private static YuvRgbMatrix CreateScaled(double red, double blue, ColorRange range, int lumaBitDepth, int chromaBitDepth)
        {
            YuvSampleRange samples = YuvSampleRange.Create(range, lumaBitDepth, chromaBitDepth);
            return new(red, blue, samples.LumaOffset, samples.LumaScale, samples.ChromaScale, samples.ChromaOffset);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public (double Red, double Green, double Blue) Convert(double luma, double cb, double cr)
        {
            if (SpecialMatrix != MatrixCoefficients.Unspecified)
            {
                return ConvertSpecial(luma, cb, cr);
            }
            double y = (luma - LumaOffset) / LumaScale;
            double blueDifference = (cb - ChromaOffset) / ChromaScale;
            double redDifference = (cr - ChromaOffset) / ChromaScale;
            double greenWeight = 1 - RedWeight - BlueWeight;
            double red = y + 2 * (1 - RedWeight) * redDifference;
            double blue = y + 2 * (1 - BlueWeight) * blueDifference;
            double green = y - 2 * BlueWeight * (1 - BlueWeight) / greenWeight * blueDifference
                - 2 * RedWeight * (1 - RedWeight) / greenWeight * redDifference;
            return (red, green, blue);
        }

        private (double Red, double Green, double Blue) ConvertSpecial(double luma, double cb, double cr)
        {
            switch (SpecialMatrix)
            {
                case MatrixCoefficients.YCgCo when !ReversibleYCgCo:
                    // H.273 equations 54 to 57 reconstruct RGB code values before range conversion.
                    double cg = cb - ChromaOffset;
                    double co = cr - ChromaOffset;
                    double t = luma - cg;
                    return (NormalizeRgb(t + co), NormalizeRgb(luma + cg), NormalizeRgb(t - co));
                case MatrixCoefficients.YCgCo:
                case MatrixCoefficients.YCgCoRe:
                case MatrixCoefficients.YCgCoRo:
                    return ConvertReversible(luma, cb, cr);
                case MatrixCoefficients.Smpte2085:
                    // Inverse of H.273 equations 76 to 78.
                    double green = (luma - LumaOffset) / LumaScale;
                    double dz = (cb - ChromaOffset) / ChromaScale;
                    double dx = (cr - ChromaOffset) / ChromaScale;
                    return (2 * dx + 0.991902 * green, green, (2 * dz + green) / 0.986566);
                default:
                    throw new InvalidOperationException("The special YCbCr matrix is invalid.");
            }
        }

        private (double Red, double Green, double Blue) ConvertReversible(double luma, double cb, double cr)
        {
            // H.273 equations 62 to 65 apply integer lifting after chroma reconstruction.
            int cg = (int)Math.Floor(cb - ChromaOffset + 0.5);
            int co = (int)Math.Floor(cr - ChromaOffset + 0.5);
            int t = (int)luma - (cg >> 1);
            int blue = Math.Clamp(t - (co >> 1), 0, MaximumRgbCode);
            return (NormalizeRgb(blue + co), NormalizeRgb(t + cg), NormalizeRgb(blue));
        }

        private double NormalizeRgb(double value) => (Math.Clamp(value, 0, MaximumRgbCode) - LumaOffset) / LumaScale;
    }
}
