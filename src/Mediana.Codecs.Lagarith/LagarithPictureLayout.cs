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
            Format = BitmapVideoFormat.Create(stream, configuration.Width, configuration.Height, pixelFormat);
            Planes = Format.CreateTightLayout();
            BufferSize = checked((int)Planes[^1].EndOffset);
        }

        internal static VideoPixelFormat GetPixelFormat(LagarithFrameType type, LagarithConfiguration configuration) => type switch
        {
            LagarithFrameType.Yuy2 => VideoPixelFormat.Yuv422P8,
            LagarithFrameType.Yv12 => VideoPixelFormat.Yuv420P8,
            LagarithFrameType.Rgba or LagarithFrameType.SolidRgba => VideoPixelFormat.GbraP8,
            LagarithFrameType.Gray or LagarithFrameType.SolidRgb when configuration.NominalBitsPerPixel == 32 => VideoPixelFormat.GbraP8,
            LagarithFrameType.Rgb or LagarithFrameType.UnalignedRgb or LagarithFrameType.Gray or LagarithFrameType.SolidRgb => VideoPixelFormat.GbrP8,
            _ => throw new NotSupportedException($"Lagarith frame type {(byte)type} is not supported.")
        };

        internal VideoFormat Format { get; }
        internal PlaneLayout[] Planes { get; }
        internal int BufferSize { get; }
    }
}
