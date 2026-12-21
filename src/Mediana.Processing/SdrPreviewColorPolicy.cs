// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Processing
{
    /// <summary>Explicit SDR interpretation for missing primaries, transfer, matrix and chroma-location labels.
    /// Keeps all declared values and range. Planar YUV with missing siting uses left chroma. RGB uses sRGB; YUV uses declared matrix/primaries
    /// before SD/HD geometry defaults. Does not modify metadata or provide HDR tone mapping.
    /// Applications should report assumptions; conversion operations remain strict unless this policy is chosen.</summary>
    public static class SdrPreviewColorPolicy
    {
        private const int MaximumSdWidth = 1024;
        private const int MaximumSdHeight = 576;
        private const int MaximumNtscHeight = 480;
        private static readonly VideoColorInfo Hd = new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709);
        private static readonly VideoColorInfo Pal = new(ColorPrimaries.Bt470Bg, TransferFunction.Bt709, MatrixCoefficients.Bt601);
        private static readonly VideoColorInfo Ntsc = new(ColorPrimaries.Smpte170M, TransferFunction.Bt709, MatrixCoefficients.Bt601);
        private static readonly VideoColorInfo Wide = new(ColorPrimaries.Bt2020, TransferFunction.Bt709, MatrixCoefficients.Bt2020NonConstant);
        private static readonly VideoColorInfo Smpte = new(ColorPrimaries.Smpte170M, TransferFunction.Smpte240M, MatrixCoefficients.Smpte240M);

        public static VideoColorInfo Resolve(VideoFormat format)
        {
            ArgumentNullException.ThrowIfNull(format);
            VideoColorInfo declared = format.GetColorInterpretation();
            if (declared.Transfer is TransferFunction.Pq or TransferFunction.Hlg)
            {
                throw new NotSupportedException("HDR preview requires a tone mapping operation.");
            }
            VideoColorInfo resolved = VideoColorPolicy.ResolveChromaLocation(format);
            if (format.PixelFormat.GetGrayBitDepth().HasValue && declared.Range == ColorRange.Unspecified)
            {
                resolved = resolved with { Range = ColorRange.Full };
            }
            if (declared.Primaries != ColorPrimaries.Unspecified && declared.Transfer != TransferFunction.Unspecified &&
                declared.Matrix != MatrixCoefficients.Unspecified)
            {
                return resolved;
            }
            VideoColorInfo defaults = SelectDefaults(format, declared);
            if (declared.Primaries == ColorPrimaries.Unspecified)
            {
                resolved = resolved with { Primaries = defaults.Primaries };
            }
            if (declared.Transfer == TransferFunction.Unspecified)
            {
                resolved = resolved with { Transfer = defaults.Transfer };
            }
            if (declared.Matrix == MatrixCoefficients.Unspecified)
            {
                resolved = resolved with { Matrix = defaults.Matrix };
            }
            return resolved;
        }

        private static VideoColorInfo SelectDefaults(VideoFormat format, VideoColorInfo declared)
        {
            if (format.PixelFormat.GetGrayBitDepth().HasValue)
            {
                return VideoColorInfo.Srgb with { Matrix = MatrixCoefficients.Bt709 };
            }
            if (RgbBytePacking.IsRgb(format.PixelFormat))
            {
                return VideoColorInfo.Srgb;
            }
            return declared.Matrix switch
            {
                MatrixCoefficients.Bt709 => Hd,
                MatrixCoefficients.Bt601 => Sd(format.FullFrameHeight ?? format.Height),
                MatrixCoefficients.Smpte240M => Smpte,
                MatrixCoefficients.Bt2020NonConstant or MatrixCoefficients.Bt2020Constant => Wide,
                MatrixCoefficients.Unspecified => FromPrimaries(format, declared),
                MatrixCoefficients.Rgb or MatrixCoefficients.Fcc or MatrixCoefficients.YCgCo or MatrixCoefficients.Smpte2085 or
                    MatrixCoefficients.ChromaticityNonConstant or MatrixCoefficients.ChromaticityConstant or MatrixCoefficients.ICtCp or
                    MatrixCoefficients.IptC2 or MatrixCoefficients.YCgCoRe or MatrixCoefficients.YCgCoRo => Geometry(format),
                _ => throw new ArgumentOutOfRangeException(nameof(format), "Invalid source matrix coefficients.")
            };
        }

        private static VideoColorInfo FromPrimaries(VideoFormat format, VideoColorInfo declared) => declared.Primaries switch
        {
            ColorPrimaries.Bt709 => Hd,
            ColorPrimaries.Bt470Bg => Pal,
            ColorPrimaries.Smpte170M => Ntsc,
            ColorPrimaries.Bt2020 => Wide,
            ColorPrimaries.Unspecified or ColorPrimaries.Bt470M or ColorPrimaries.Film or ColorPrimaries.Xyz or
                ColorPrimaries.DciP3 or ColorPrimaries.DisplayP3 or ColorPrimaries.Ebu3213 => Geometry(format),
            _ => throw new ArgumentOutOfRangeException(nameof(format), "Invalid source color primaries.")
        };

        private static VideoColorInfo Geometry(VideoFormat format)
        {
            int height = format.FullFrameHeight ?? format.Height;
            return format.Width <= MaximumSdWidth && height <= MaximumSdHeight ? Sd(height) : Hd;
        }

        private static VideoColorInfo Sd(int height) => height <= MaximumNtscHeight ? Ntsc : Pal;
    }
}
