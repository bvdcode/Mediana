// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Images.Heif;
using Mediana.Codecs.OpenExr;
using Mediana.Codecs.Tga;
using Mediana.Codecs.Pnm;
using Mediana.Codecs.Qoi;
using Mediana.Codecs.Bmp;
using Mediana.Codecs.Gif;
using Mediana.Codecs.Tiff;
using Mediana.Codecs.Webp;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.Png;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Imaging
{
    /// <summary>Common embedded-image decoding and sRGB preparation. Does not load external files or URLs.</summary>
    public static class ImageResources
    {
        /// <summary>Managed raster defaults (HEIC, AVIF, PNG, JPEG, WebP, GIF, TIFF, BMP, ICO, QOI, PNM, TGA and OpenEXR). A supplied context replaces this registry, including for nested images.</summary>
        public static ImageDecodeContext DefaultDecoders { get; } = new([
            new AvifImageDecoder(SampleAspectRatio.Square), new HeicImageDecoder(SampleAspectRatio.Square), new OpenExrImageDecoder(), new BmpImageDecoder(), new EmfImageDecoder(), new IcoImageDecoder(), new AniImageDecoder(), new GifImageDecoder(), new TiffImageDecoder(), new WebpImageDecoder(), new QoiImageDecoder(), new PnmImageDecoder(), new TgaImageDecoder(),
            new PngImageDecoder(new() { MaximumPixels = Array.MaxLength / 4, MaximumEncodedBytes = Array.MaxLength }),
            new JpegImageDecoder(new() { MaximumPixels = Array.MaxLength / 4, MaximumEncodedBytes = Array.MaxLength })]);

        public static async ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeContext decoders,
            ImageDecodeRequest request, MediaBufferAllocator allocator, Func<VideoFormat, VideoColorInfo>? colorResolver = null,
            CancellationToken cancellationToken = default)
        {
            using VideoFrame frame = await decoders.DecodeAsync(encoded, request, allocator, cancellationToken).ConfigureAwait(false);
            return Prepare(frame, request, allocator, colorResolver, cancellationToken);
        }

        public static VideoFrame DecodeSynchronously(ReadOnlyMemory<byte> encoded, ImageDecodeContext decoders,
            ImageDecodeRequest request, MediaBufferAllocator allocator, Func<VideoFormat, VideoColorInfo>? colorResolver = null,
            CancellationToken cancellationToken = default)
        {
            using VideoFrame frame = decoders.Decode(encoded, request, allocator, cancellationToken);
            return Prepare(frame, request, allocator, colorResolver, cancellationToken);
        }

        private static VideoFrame Prepare(VideoFrame frame, ImageDecodeRequest request, MediaBufferAllocator allocator,
            Func<VideoFormat, VideoColorInfo>? colorResolver, CancellationToken token)
        {
            return SrgbConverter.ApplyWithColorPolicy(frame, Resolve, allocator, token);

            VideoColorInfo Resolve(VideoFormat format)
            {
                VideoColorInfo declared = format.GetColorInterpretation();
                VideoColorInfo color = colorResolver?.Invoke(format) ?? declared;
                if (declared != color) { request.WarningHandler?.Invoke("An embedded image uses the configured interpretation for missing color labels."); }
                return color;
            }
        }
    }
}
