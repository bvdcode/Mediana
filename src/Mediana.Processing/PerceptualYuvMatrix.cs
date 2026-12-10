// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal readonly struct PerceptualYuvMatrix : IYuvDecodeMatrix
    {
        // H.273 §8.3, equations 14–22 and 79–87.
        private static readonly RgbMatrix IctcpLmsToRgb = Invert4096(1688, 2146, 262, 683, 2951, 462, 99, 309, 3688);
        private static readonly RgbMatrix IptLmsToRgb = Invert4096(1747, 2169, 180, 673, 3029, 394, 50, 207, 3839);
        private static readonly RgbMatrix IctcpPqToLms = Invert4096(2048, 2048, 0, 6610, -13613, 7003, 17933, -17390, -543);
        private static readonly RgbMatrix IctcpHlgToLms = Invert4096(2048, 2048, 0, 3625, -7465, 3840, 9500, -9212, -288);
        private static readonly RgbMatrix IptPqToLms = Invert4096(1638, 1638, 820, 18248, -19870, 1622, 3300, 1463, -4763);

        private readonly YuvSampleRange range;
        private readonly RgbMatrix encodedToLms;
        private readonly RgbMatrix lmsToRgb;
        private readonly double[] transfer;

        public static bool ProducesLinearRgb => true;

        public PerceptualYuvMatrix(VideoColorInfo color, int lumaBitDepth, int chromaBitDepth)
        {
            range = YuvSampleRange.Create(color.Range, lumaBitDepth, chromaBitDepth);
            (encodedToLms, lmsToRgb, transfer) = (color.Matrix, color.Transfer, color.Primaries) switch
            {
                (MatrixCoefficients.ICtCp, TransferFunction.Pq, ColorPrimaries.Bt2020) => (IctcpPqToLms, IctcpLmsToRgb, HdrTransfer.Pq),
                (MatrixCoefficients.ICtCp, TransferFunction.Hlg, ColorPrimaries.Bt2020) => (IctcpHlgToLms, IctcpLmsToRgb, HdrTransfer.Hlg),
                (MatrixCoefficients.IptC2, TransferFunction.Pq, _) => (IptPqToLms, IptLmsToRgb, HdrTransfer.Pq),
                _ => throw new NotSupportedException($"The {color.Matrix} matrix is not supported with {color.Transfer} transfer and {color.Primaries} primaries.")
            };
        }

        public (double Red, double Green, double Blue) Convert(double luma, double cb, double cr)
        {
            (double y, double u, double v) = range.Normalize(luma, cb, cr);
            (double l, double m, double s) = encodedToLms.Transform(y, u, v);
            return lmsToRgb.Transform(HdrTransfer.Sample(transfer, l), HdrTransfer.Sample(transfer, m), HdrTransfer.Sample(transfer, s));
        }

        private static RgbMatrix Invert4096(int a, int b, int c, int d, int e, int f, int g, int h, int i)
        {
            const double scale = 1.0 / 4096;
            return new RgbMatrix(a * scale, b * scale, c * scale, d * scale, e * scale, f * scale,
                g * scale, h * scale, i * scale).Inverse();
        }
    }
}
