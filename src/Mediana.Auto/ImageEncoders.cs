// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Png;
using Mediana.Codecs.Jpeg;
using Mediana.Core.Metadata;
using Mediana.Codecs.Webp;

namespace Mediana
{
    internal static class ImageEncoders
    {
        internal static IImageEncoder Png(ImageOutputSettings settings)
        {
            if (settings.Compression is not (null or ImageCompressionMode.Lossless) || settings.Quality is not null || settings.ChromaSampling is not null)
            {
                throw new NotSupportedException("PNG uses lossless compression and does not accept quality or chroma sampling settings.");
            }
            return new PngImageEncoder();
        }

        internal static IImageEncoder Jpeg(ImageOutputSettings settings)
        {
            if (settings.Compression is not (null or ImageCompressionMode.Lossy))
            {
                throw new NotSupportedException("JPEG uses lossy compression.");
            }
            return new JpegImageEncoder(new()
            {
                Quality = settings.Quality ?? 75,
                ChromaSampling = settings.ChromaSampling ?? VideoChromaSampling.Sampling420,
                BackgroundColor = new(255, 255, 255)
            });
        }

        internal static WebpEncodingOptions Webp(ImageOutputSettings settings)
        {
            if (settings.ChromaSampling is not null) { throw new NotSupportedException("WebP does not accept a chroma sampling setting."); }
            if (settings.Quality is < 0 or > 100) { throw new ArgumentOutOfRangeException(nameof(settings), "Image quality must be between 0 and 100."); }
            WebpCompression compression = settings.Compression switch
            {
                null or ImageCompressionMode.Lossless => WebpCompression.Lossless,
                ImageCompressionMode.Lossy => WebpCompression.Lossy,
                _ => throw new ArgumentOutOfRangeException(nameof(settings))
            };
            if (compression == WebpCompression.Lossless && settings.Quality is not null)
            {
                throw new ArgumentException("Image quality controls lossy compression.", nameof(settings));
            }
            return new() { Compression = compression, Quality = settings.Quality ?? 75 };
        }
    }
}
