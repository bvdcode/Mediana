// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Images.Heif.Container;

namespace Mediana.Images.Heif
{
    /// <summary>Decodes an AVIF primary still image with the managed AV1 codec and HEIF item graph.</summary>
    public class AvifImageDecoder : IImageDecoder
    {
        private readonly SampleAspectRatio sampleAspectRatio;
        private readonly HeicDecodeOptions options;

        public AvifImageDecoder(SampleAspectRatio sampleAspectRatio, HeicDecodeOptions? options = null)
        {
            sampleAspectRatio.Validate();
            this.sampleAspectRatio = sampleAspectRatio;
            this.options = options ?? HeicDecodeOptions.Default;
        }

        public string ImplementationId => "avif.managed.image";
        public int ProbeLength => 512;
        public ImageDecoderFeatures Features => ImageDecoderFeatures.SingleImage;

        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null) => HeifFileType.IsAvif(prefix);

        public ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(Features);
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanDecode(encoded.Span)) { throw new InvalidDataException("AVIF file brand is missing."); }

            HeifImageDocument document = new(encoded, options, HeifBox.Code("av01"), request.MaximumPixels);
            AvifImageItemDecoder decoder = new(allocator, options.ChromaFilter);
            return new(document.DecodePrimaryFrameAsync(sampleAspectRatio, allocator, cancellationToken, decoder, request.WarningHandler));
        }
    }
}
