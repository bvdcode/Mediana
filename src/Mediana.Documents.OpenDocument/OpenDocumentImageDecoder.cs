// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Documents.OpenXml;
using Mediana.Documents.Word;
using Mediana.Drawing;
using System.Xml.Linq;

namespace Mediana.Documents.OpenDocument
{
    /// <summary>Renders packaged OpenDocument text pages, worksheets and static slides.</summary>
    public class OpenDocumentImageDecoder(WordReaderOptions? readerOptions = null, WordLayoutOptions? layoutOptions = null,
        WordRenderOptions? renderOptions = null) : IImageDecoder, IImageInfoReader
    {
        public string ImplementationId => "opendocument.managed.image";
        public int ProbeLength => OfficeZipMediaType.ProbeLength;
        public ImageDecoderFeatures Features => ImageDecoderFeatures.Pages;

        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null) =>
            OpenDocumentXml.Kind(OfficeZipMediaType.OpenDocument(prefix)) != OpenDocumentKind.Unknown;

        public ValueTask<ImageInfo> ReadInfoAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default)
        {
            WordReaderOptions options = readerOptions ?? new();
            using OpenDocumentPackage package = new(encoded, options.Package, cancellationToken);
            WordPageGeometry geometry = package.Kind switch
            {
                OpenDocumentKind.Text => TextGeometry(package),
                OpenDocumentKind.Spreadsheet => package.Styles.Geometry(null, options.DefaultPageSize ?? WordPageSize.A4),
                OpenDocumentKind.Presentation => package.Styles.Geometry((string?)package.Body.Elements(OpenDocumentXml.Draw + "page")
                    .FirstOrDefault()?.Attribute(OpenDocumentXml.Draw + "master-page-name")),
                _ => throw new NotSupportedException("Unsupported OpenDocument media type.")
            };
            return ValueTask.FromResult(new ImageInfo(OpenDocumentXml.Identifier(package.Kind), geometry.Width, geometry.Height, ImageDimensionUnit.Points));
        }

        public async ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(Features);
            WordReaderOptions options = readerOptions ?? new();
            if (options.MaximumBlocks <= 0 || options.MaximumCharacters <= 0) { throw new ArgumentOutOfRangeException(nameof(readerOptions)); }
            using OpenDocumentPackage package = new(encoded, options.Package, cancellationToken);
            OpenDocumentTextLayout text = new(package, options);
            if (package.Kind == OpenDocumentKind.Presentation)
            {
                WordLayoutOptions settings = await WordPageImage.SettingsAsync(request, layoutOptions, cancellationToken).ConfigureAwait(false);
                (WordLayout layout, Rgba32? background) = new OpenDocumentSlides(package, text, options, settings).Build(request.PageIndex);
                WordRenderOptions? render = background is Rgba32 color ? (renderOptions ?? new()) with { Background = color } : renderOptions;
                return await WordPageImage.RenderAsync(layout, 1, request, allocator, render, cancellationToken).ConfigureAwait(false);
            }
            WordDocument document = package.Kind switch
            {
                OpenDocumentKind.Text => ReadText(package, text),
                OpenDocumentKind.Spreadsheet => new OpenDocumentSheets(package, text, options).Read(),
                _ => throw new NotSupportedException("Unsupported OpenDocument media type.")
            };
            return await WordPageImage.RenderAsync(document, request, allocator, layoutOptions, renderOptions, cancellationToken).ConfigureAwait(false);
        }

        private static WordDocument ReadText(OpenDocumentPackage package, OpenDocumentTextLayout text)
        {
            WordMarginContent empty = new([], [], []);
            return new([new(text.Blocks(package.Body.Elements()), TextGeometry(package), empty, empty, WordSectionStart.NextPage, false, false)], []);
        }

        private static WordPageGeometry TextGeometry(OpenDocumentPackage package)
        {
            XElement? first = package.Body.Elements().FirstOrDefault(item => item.Name == OpenDocumentXml.Text + "p" || item.Name == OpenDocumentXml.Text + "h");
            return package.Styles.Geometry(package.Styles.MasterFor("paragraph", (string?)first?.Attribute(OpenDocumentXml.Text + "style-name")));
        }
    }
}
