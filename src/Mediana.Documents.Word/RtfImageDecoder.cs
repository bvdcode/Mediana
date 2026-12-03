// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Documents.Word
{
    /// <summary>Renders a page from a Rich Text Format document.</summary>
    public class RtfImageDecoder(WordReaderOptions? readerOptions = null, WordLayoutOptions? layoutOptions = null,
        WordRenderOptions? renderOptions = null) : IImageDecoder, IImageInfoReader
    {
        public string ImplementationId => "rtf.managed.image";
        public int ProbeLength => 6;
        public ImageDecoderFeatures Features => ImageDecoderFeatures.Pages;
        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null) => RtfReader.HasSignature(prefix);

        public ValueTask<ImageInfo> ReadInfoAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default)
        {
            WordPageSize size = RtfReader.Read(encoded, readerOptions, cancellationToken).PageSize;
            return ValueTask.FromResult(new ImageInfo("rtf", size.Width, size.Height, ImageDimensionUnit.Points));
        }

        public ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(Features);
            WordDocument document = RtfReader.Read(encoded, readerOptions, cancellationToken);
            return WordPageImage.RenderAsync(document, request, allocator, layoutOptions, renderOptions, cancellationToken);
        }
    }
}
