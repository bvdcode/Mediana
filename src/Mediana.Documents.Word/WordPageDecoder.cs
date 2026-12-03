// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Documents.OpenXml;

namespace Mediana.Documents.Word
{
    /// <summary>Adapts Word pagination and direct rasterization to the shared Open XML image registration.</summary>
    public class WordPageDecoder(WordReaderOptions? readerOptions = null, WordLayoutOptions? layoutOptions = null,
        WordRenderOptions? renderOptions = null) : IOpenXmlPageDecoder
    {
        public string ContentType => WordReader.DocumentContentType;
        public IReadOnlyList<string> RelationshipTypes => OpenXmlPackage.OfficeDocumentRelationships;

        public ImageInfo ReadInfo(OpenXmlPackage package, string mainPart, CancellationToken cancellationToken = default)
        {
            WordPageSize size = WordReader.ReadPageSize(package, mainPart, readerOptions ?? new(), cancellationToken);
            return new("docx", size.Width, size.Height, ImageDimensionUnit.Points,
                metadata: new("document", [new("ooxml", "main_part", mainPart), new("ooxml", "content_type", ContentType),
                    new("word", "first_section_width_points", size.Width), new("word", "first_section_height_points", size.Height)]));
        }

        public ValueTask<VideoFrame> DecodeAsync(OpenXmlPackage package, string mainPart, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(ImageDecoderFeatures.Pages);
            WordDocument document = WordReader.Read(package, mainPart, readerOptions ?? new(), cancellationToken);
            return WordPageImage.RenderAsync(document, request, allocator, layoutOptions, renderOptions, cancellationToken);
        }
    }
}
