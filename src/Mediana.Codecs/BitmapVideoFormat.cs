// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Codecs
{
    internal static class BitmapVideoFormat
    {
        internal static VideoFormat Create(EncodedStreamInfo stream, int width, int height, VideoPixelFormat pixels,
            MatrixCoefficients matrix = MatrixCoefficients.Unspecified)
        {
            bool rgb = pixels == VideoPixelFormat.Rgba32 || pixels is PlanarVideoPixelFormat { ColorModel: PlanarColorModel.Gbr };
            VideoColorInfo color = rgb
                ? new(Matrix: MatrixCoefficients.Rgb, Range: ColorRange.Full)
                : new(Matrix: matrix);
            return new(width, height, pixels, color, stream.AspectRatioDescription?.Value, stream.ColorDescription);
        }

        internal static VideoStreamMetadata Describe(VideoFormat format)
        {
            VideoPixelFormat pixels = format.PixelFormat;
            VideoChromaSampling sampling;
            int depth;
            int? chromaDepth;
            if (pixels.GetGrayBitDepth() is int precision)
            {
                sampling = VideoChromaSampling.Monochrome;
                depth = precision;
                chromaDepth = null;
            }
            else if (pixels is PlanarVideoPixelFormat planar)
            {
                sampling = (planar.HorizontalSubsampling, planar.VerticalSubsampling) switch
                {
                    (1, 1) => VideoChromaSampling.Sampling444,
                    (2, 1) => VideoChromaSampling.Sampling422,
                    (2, 2) => VideoChromaSampling.Sampling420,
                    (4, 1) => VideoChromaSampling.Sampling411,
                    (1, 2) => VideoChromaSampling.Sampling440,
                    (4, 4) => VideoChromaSampling.Sampling410,
                    _ => throw new NotSupportedException("The bitmap video chroma sampling is unknown.")
                };
                depth = planar.BitDepth;
                chromaDepth = planar.ChromaBitDepth;
            }
            else if (pixels == VideoPixelFormat.Rgba32)
            {
                sampling = VideoChromaSampling.Sampling444;
                depth = 8;
                chromaDepth = 8;
            }
            else
            {
                throw new NotSupportedException("The bitmap video sample layout is unknown.");
            }
            VideoStreamConfiguration description = new(format.Width, format.Height, sampling, depth, chromaDepth,
                sampleAspectRatio: format.SampleAspectRatio, color: format.GetColorInterpretation())
            {
                PixelFormat = pixels
            };
            return new([description]);
        }
    }
}
