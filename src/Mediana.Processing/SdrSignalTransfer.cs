// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal readonly struct SdrSignalTransfer(TransferFunction transfer, bool signedSrgb = false)
    {
        // Rec. ITU-T H.273 §8.2 and Table 3. Knees match the value and slope of the adjoining segments.
        private const double Bt709Slope = 4.5;
        private const double Bt709Alpha = 1.099296826809443;
        private const double Bt709Beta = 0.0180539685108078;
        private const double Smpte240Slope = 4;
        private const double Smpte240Alpha = 1.111572195921731;
        private const double Smpte240Beta = 0.0228215855294450;
        private const double SrgbSlope = 12.92;
        private const double SrgbAlpha = 1.055010718947587;
        private const double SrgbBeta = 0.00304128256012752;
        private const double VideoPower = 0.45;
        private const double CinemaExponent = 2.6;
        private const double CinemaScale = 52.37 / 48;

        internal double Encode(double linear)
        {
            double nominal = Math.Clamp(linear, 0, 1);
            return transfer switch
            {
                TransferFunction.Bt709 or TransferFunction.Bt709Oetf => EncodeKnee(nominal, Bt709Slope, Bt709Alpha, Bt709Beta, VideoPower),
                TransferFunction.Smpte240M => EncodeKnee(nominal, Smpte240Slope, Smpte240Alpha, Smpte240Beta, VideoPower),
                TransferFunction.Srgb => EncodeSrgb(linear, nominal),
                TransferFunction.Linear => nominal,
                TransferFunction.Gamma22 => Math.Pow(nominal, 1 / 2.2),
                TransferFunction.Gamma28 => Math.Pow(nominal, 1 / 2.8),
                TransferFunction.Log100 => EncodeLog(nominal, 2),
                TransferFunction.Log316 => EncodeLog(nominal, 2.5),
                TransferFunction.Iec61966_2_4 => EncodeExtendedBt709(linear, 1),
                TransferFunction.Bt1361Extended => EncodeExtendedBt709(linear, 0.25),
                TransferFunction.Smpte428 => Math.Pow(Math.Clamp(linear / CinemaScale, 0, 1), 1 / CinemaExponent),
                TransferFunction.Pq or TransferFunction.Hlg or TransferFunction.Unspecified => throw new NotSupportedException($"The {transfer} transfer has no SDR signal curve."),
                _ => throw new ArgumentOutOfRangeException(nameof(transfer))
            };
        }

        internal double Decode(double encoded)
        {
            double nominal = Math.Clamp(encoded, 0, 1);
            return transfer switch
            {
                TransferFunction.Bt709 or TransferFunction.Bt709Oetf => DecodeKnee(nominal, Bt709Slope, Bt709Alpha, Bt709Beta, VideoPower),
                TransferFunction.Smpte240M => DecodeKnee(nominal, Smpte240Slope, Smpte240Alpha, Smpte240Beta, VideoPower),
                TransferFunction.Srgb => DecodeSrgb(encoded, nominal),
                TransferFunction.Linear => nominal,
                TransferFunction.Gamma22 => Math.Pow(nominal, 2.2),
                TransferFunction.Gamma28 => Math.Pow(nominal, 2.8),
                TransferFunction.Log100 => DecodeLog(nominal, 2),
                TransferFunction.Log316 => DecodeLog(nominal, 2.5),
                TransferFunction.Iec61966_2_4 => DecodeExtendedBt709(encoded, 1),
                TransferFunction.Bt1361Extended => DecodeExtendedBt709(encoded, 0.25),
                TransferFunction.Smpte428 => Math.Pow(nominal, CinemaExponent) * CinemaScale,
                TransferFunction.Pq or TransferFunction.Hlg or TransferFunction.Unspecified => throw new NotSupportedException($"The {transfer} transfer has no SDR signal curve."),
                _ => throw new ArgumentOutOfRangeException(nameof(transfer))
            };
        }

        private double EncodeSrgb(double linear, double nominal) => signedSrgb
            ? Math.CopySign(EncodeKnee(Math.Abs(linear), SrgbSlope, SrgbAlpha, SrgbBeta, 1 / 2.4), linear)
            : EncodeKnee(nominal, SrgbSlope, SrgbAlpha, SrgbBeta, 1 / 2.4);

        private double DecodeSrgb(double encoded, double nominal) => signedSrgb
            ? Math.CopySign(DecodeKnee(Math.Abs(encoded), SrgbSlope, SrgbAlpha, SrgbBeta, 1 / 2.4), encoded)
            : DecodeKnee(nominal, SrgbSlope, SrgbAlpha, SrgbBeta, 1 / 2.4);

        private static double EncodeExtendedBt709(double linear, double negativeScale)
        {
            double scale = linear < 0 ? negativeScale : 1;
            double magnitude = EncodeKnee(Math.Abs(linear) / scale, Bt709Slope, Bt709Alpha, Bt709Beta, VideoPower);
            return Math.CopySign(magnitude * scale, linear);
        }

        private static double DecodeExtendedBt709(double encoded, double negativeScale)
        {
            double scale = encoded < 0 ? negativeScale : 1;
            double magnitude = DecodeKnee(Math.Abs(encoded) / scale, Bt709Slope, Bt709Alpha, Bt709Beta, VideoPower);
            return Math.CopySign(magnitude * scale, encoded);
        }

        private static double EncodeKnee(double linear, double slope, double alpha, double beta, double power) => linear < beta
            ? slope * linear
            : alpha * Math.Pow(linear, power) - (alpha - 1);

        private static double DecodeKnee(double encoded, double slope, double alpha, double beta, double power) => encoded < slope * beta
            ? encoded / slope
            : Math.Pow((encoded + (alpha - 1)) / alpha, 1 / power);

        private static double EncodeLog(double linear, double logRange) => Math.Max(0, 1 + Math.Log10(linear) / logRange);

        // Code zero represents the entire interval below the logarithm's lower endpoint.
        private static double DecodeLog(double encoded, double logRange) => Math.Pow(10, logRange * (encoded - 1));
    }
}
