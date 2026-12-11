// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal readonly struct ConstantLuminanceYuvMatrix : IYuvDecodeMatrix
    {
        private readonly YuvSampleRange range;
        private readonly TransferFunction transfer;
        private readonly SdrSignalTransfer sdr;
        private readonly double redWeight;
        private readonly double greenWeight;
        private readonly double blueWeight;
        private readonly double negativeRed;
        private readonly double positiveRed;
        private readonly double negativeBlue;
        private readonly double positiveBlue;

        public static bool ProducesLinearRgb => false;

        public ConstantLuminanceYuvMatrix(VideoColorInfo color, int lumaBitDepth, int chromaBitDepth)
        {
            range = YuvSampleRange.Create(color.Range, lumaBitDepth, chromaBitDepth);
            transfer = color.Transfer;
            sdr = transfer is TransferFunction.Pq or TransferFunction.Hlg ? default : new(transfer, signedSrgb: true);
            (redWeight, greenWeight, blueWeight) = color.Matrix switch
            {
                MatrixCoefficients.Bt2020Constant => (0.2627, 0.6780, 0.0593),
                MatrixCoefficients.ChromaticityConstant => RgbPrimariesTransform.GetLumaWeights(color.Primaries),
                _ => throw new ArgumentException("The matrix must describe constant luminance.", nameof(color))
            };
            if (greenWeight <= 0)
            {
                throw new NotSupportedException($"Constant luminance cannot recover green for {color.Primaries} primaries.");
            }
            // H.273 §8.3, equations 66–75.
            negativeRed = 2 * Encode(1 - redWeight);
            positiveRed = 2 * (1 - Encode(redWeight));
            negativeBlue = 2 * Encode(1 - blueWeight);
            positiveBlue = 2 * (1 - Encode(blueWeight));
        }

        public (double Red, double Green, double Blue) Convert(double luma, double cb, double cr)
        {
            (double y, double u, double v) = range.Normalize(luma, cb, cr);
            double red = y + v * (v <= 0 ? negativeRed : positiveRed);
            double blue = y + u * (u <= 0 ? negativeBlue : positiveBlue);
            double green = (Decode(y) - redWeight * Decode(red) - blueWeight * Decode(blue)) / greenWeight;
            return (red, Encode(green), blue);
        }

        private double Encode(double value) => transfer switch
        {
            TransferFunction.Pq => HdrTransfer.EncodeNormalizedPq(value),
            TransferFunction.Hlg => HdrTransfer.EncodeHlg(value),
            _ => sdr.Encode(value)
        };

        private double Decode(double value) => transfer switch
        {
            TransferFunction.Pq => HdrTransfer.Sample(HdrTransfer.Pq, value) / HdrTransfer.PqPeakLuminance,
            TransferFunction.Hlg => HdrTransfer.Sample(HdrTransfer.Hlg, value),
            _ => sdr.Decode(value)
        };
    }
}
