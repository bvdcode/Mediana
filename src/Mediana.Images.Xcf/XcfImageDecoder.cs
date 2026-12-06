// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Images.Xcf
{
    /// <summary>Renders the saved raster layers of supported GIMP XCF images to straight RGBA8.</summary>
    public class XcfImageDecoder : ISynchronousImageDecoder, IImageInfoReader
    {
        public const string Id = "xcf.managed.image";
        public string ImplementationId => Id;
        public int ProbeLength => 9;
        public ImageDecoderFeatures Features => ImageDecoderFeatures.SingleImage;

        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null) => prefix.StartsWith("gimp xcf "u8);

        public ValueTask<ImageInfo> ReadInfoAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            XcfDocument document = new(encoded.Span, cancellationToken);
            return ValueTask.FromResult(new ImageInfo("xcf", document.Width, document.Height, ImageDimensionUnit.Pixels,
                metadata: new("image", [new("xcf", "version", document.Version), new("xcf", "color_model", document.ColorModel),
                    new("xcf", "precision", document.Precision), new("xcf", "compression", document.Compression),
                    new("xcf", "layers", document.LayerCount), new("xcf", "embedded_color_profile", !document.Profile.IsEmpty)])));
        }

        public ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Decode(encoded, request, allocator, cancellationToken));

        public VideoFrame Decode(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(Features);
            cancellationToken.ThrowIfCancellationRequested();
            XcfDocument document = new(encoded.Span, cancellationToken);
            long pixels = (long)document.Width * document.Height;
            if (request.MaximumPixels is int limit && pixels > limit)
            { throw new InvalidDataException("XCF source exceeds MaximumPixels."); }
            if (pixels > Array.MaxLength / 4) { throw new NotSupportedException("XCF canvas exceeds the supported frame size."); }
            if (document.Version > 23 || document.Precision is not (100 or 150 or 175) && (document.Version != 4 || document.Precision != 0))
            { throw new NotSupportedException($"XCF version {document.Version} or precision {document.Precision} is not supported."); }
            if (document.Compression > 2) { throw new NotSupportedException($"XCF compression {document.Compression} is not supported."); }
            if (!document.Profile.IsEmpty && (document.ColorModel == 1 || document.LinearSamples))
            { throw new NotSupportedException("XCF grayscale or linear-encoded images with ICC profiles are not supported."); }
            return XcfRenderer.Render(document, allocator, cancellationToken);
        }
    }
}
