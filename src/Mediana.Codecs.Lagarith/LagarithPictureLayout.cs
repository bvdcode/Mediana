// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Lagarith
{
    internal class LagarithPictureLayout
    {
        internal LagarithPictureLayout(EncodedStreamInfo stream, LagarithConfiguration configuration, VideoPixelFormat pixelFormat)
        {
            VideoColorInfo? color = pixelFormat is PlanarVideoPixelFormat { ColorModel: PlanarColorModel.Gbr }
                ? new(Matrix: MatrixCoefficients.Rgb, Range: ColorRange.Full) : null;
            Format = new(configuration.Width, configuration.Height, pixelFormat, color,
                stream.AspectRatioDescription?.Value, stream.ColorDescription);
            Planes = Format.CreateTightLayout();
            BufferSize = checked((int)Planes[^1].EndOffset);
        }

        internal VideoFormat Format { get; }
        internal PlaneLayout[] Planes { get; }
        internal int BufferSize { get; }
    }
}
