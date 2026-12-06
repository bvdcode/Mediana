// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal static class RgbPrimariesTransform
    {
        private const double D65X = 0.3127;
        private const double D65Y = 0.3290;
        private const double IlluminantCX = 0.310;
        private const double IlluminantCY = 0.316;
        private const double EqualEnergyWhite = 1.0 / 3;
        private static readonly RgbMatrix XyzToSrgb = ToXyz(RgbChromaticities.Bt709).Inverse();

        internal static RgbMatrix PcsD50ToSrgb { get; } = AdaptWhiteToSrgb(0.9642, 0.8249);

        private static RgbMatrix AdaptWhiteToSrgb(double whiteX, double whiteZ)
        {
            // ICC.1 Annex E: Bradford adaptation from PCS D50 to the sRGB D65 white.
            RgbMatrix bradford = new(0.8951, 0.2664, -0.1614, -0.7502, 1.7135, 0.0367, 0.0389, -0.0685, 1.0296);
            (double sx, double sy, double sz) = bradford.Transform(whiteX, 1, whiteZ);
            (double dx, double dy, double dz) = bradford.Transform(D65X / D65Y, 1, (1 - D65X - D65Y) / D65Y);
            if (sx == 0 || sy == 0 || sz == 0) { throw new ArgumentException("RGB white-point adaptation is singular."); }
            return XyzToSrgb.Multiply(bradford.Inverse().ScaleColumns(dx / sx, dy / sy, dz / sz).Multiply(bradford));
        }

        public static RgbMatrix ToSrgb(ColorPrimaries primaries)
        {
            if (primaries == ColorPrimaries.Bt709)
            {
                return RgbMatrix.Identity;
            }
            return ConvertToSrgb(GetChromaticities(primaries));
        }

        internal static RgbMatrix ToSrgb(RgbChromaticities chromaticities)
        {
            chromaticities.Validate();
            return ConvertToSrgb(chromaticities);
        }

        internal static RgbMatrix ToSrgbFromXyz(double whiteX, double whiteY) => whiteX == D65X && whiteY == D65Y
            ? XyzToSrgb
            : AdaptWhiteToSrgb(whiteX / whiteY, (1 - whiteX - whiteY) / whiteY);

        internal static (double Red, double Green, double Blue) GetLumaWeights(ColorPrimaries primaries)
        {
            RgbMatrix source = ToXyz(GetChromaticities(primaries));
            return (source.M21, source.M22, source.M23);
        }

        private static RgbMatrix ConvertToSrgb(RgbChromaticities chromaticities) =>
            ToSrgbFromXyz(chromaticities.WhiteX, chromaticities.WhiteY).Multiply(ToXyz(chromaticities));

        // Rec. ITU-T H.273, Table 2.
        private static RgbChromaticities GetChromaticities(ColorPrimaries primaries) => primaries switch
        {
            ColorPrimaries.Bt709 => RgbChromaticities.Bt709,
            ColorPrimaries.Bt470M => new(0.670, 0.330, 0.210, 0.710, 0.140, 0.080, IlluminantCX, IlluminantCY),
            ColorPrimaries.Bt470Bg => new(0.640, 0.330, 0.290, 0.600, 0.150, 0.060, D65X, D65Y),
            ColorPrimaries.Smpte170M => new(0.630, 0.340, 0.310, 0.595, 0.155, 0.070, D65X, D65Y),
            ColorPrimaries.Film => new(0.681, 0.319, 0.243, 0.692, 0.145, 0.049, IlluminantCX, IlluminantCY),
            ColorPrimaries.Bt2020 => new(0.708, 0.292, 0.170, 0.797, 0.131, 0.046, D65X, D65Y),
            ColorPrimaries.Xyz => new(1, 0, 0, 1, 0, 0, EqualEnergyWhite, EqualEnergyWhite),
            ColorPrimaries.DciP3 => new(0.680, 0.320, 0.265, 0.690, 0.150, 0.060, 0.314, 0.351),
            ColorPrimaries.DisplayP3 => new(0.680, 0.320, 0.265, 0.690, 0.150, 0.060, D65X, D65Y),
            ColorPrimaries.Ebu3213 => new(0.630, 0.340, 0.295, 0.605, 0.155, 0.077, D65X, D65Y),
            ColorPrimaries.Unspecified => throw new NotSupportedException("The source color primaries are unspecified."),
            _ => throw new ArgumentOutOfRangeException(nameof(primaries))
        };

        private static RgbMatrix ToXyz(RgbChromaticities chromaticities)
        {
            RgbMatrix basis = new(chromaticities.RedX, chromaticities.GreenX, chromaticities.BlueX,
                chromaticities.RedY, chromaticities.GreenY, chromaticities.BlueY,
                1 - chromaticities.RedX - chromaticities.RedY,
                1 - chromaticities.GreenX - chromaticities.GreenY,
                1 - chromaticities.BlueX - chromaticities.BlueY);
            double whiteX = chromaticities.WhiteX / chromaticities.WhiteY;
            double whiteZ = (1 - chromaticities.WhiteX - chromaticities.WhiteY) / chromaticities.WhiteY;
            (double red, double green, double blue) = basis.Inverse().Transform(whiteX, 1, whiteZ);
            return basis.ScaleColumns(red, green, blue);
        }
    }
}
