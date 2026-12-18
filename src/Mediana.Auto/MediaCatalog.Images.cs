// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jbig2;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.Jpeg2000;
using Mediana.Codecs.Png;
using Mediana.Core.Video;
using Mediana.Documents.CompoundOffice;
using Mediana.Documents.OpenDocument;
using Mediana.Documents.OpenXml;
using Mediana.Documents.Pdf;
using Mediana.Documents.Presentation;
using Mediana.Documents.Word;
using Mediana.Images.Heif;
using Mediana.Images.Insta360;
using Mediana.Images.Svg;
using Mediana.Images.Tgs;
using Mediana.Models.Mesh;
using Mediana.Images.Metadata;
using Mediana.Processing;

namespace Mediana
{
    [CatalogExclude<JpegImageDecoder>]
    internal partial class MediaCatalog
    {
        private static readonly JpegImageDecoder Jpeg = new(new()
        {
            MaximumEncodedBytes = ImageDefaults.MaximumBufferLength,
            MaximumPixels = ImageDefaults.MaximumRgbaPixels
        });

        internal MediaEngineBuilder AddVisuals(MediaEngineBuilder builder) =>
            AddImages(AddInspectors(builder.UseResources(MediaTextResources.Shared)));

        [CatalogProvider]
        private static Insta360JpegImageDecoder CameraJpeg => new(Jpeg);
        [CatalogProvider]
        private static PsdThumbnailImageDecoder Psd => new(Jpeg);
        [CatalogProvider]
        private static PngImageDecoder Png => new(new()
        {
            MaximumEncodedBytes = ImageDefaults.MaximumBufferLength,
            MaximumPixels = ImageDefaults.MaximumRgbaPixels
        });
        [CatalogProvider]
        private static AvifImageInspector AvifInspector => new(new HeicDecodeOptions(maxInputBytes: ImageDefaults.MaximumBufferLength));
        [CatalogProvider]
        private static AvifImageDecoder Avif => new(SampleAspectRatio.Square,
            new HeicDecodeOptions(maxInputBytes: ImageDefaults.MaximumBufferLength, maxPixels: ImageDefaults.MaximumRgbaPixels));
        [CatalogProvider]
        private static HeicImageDecoder Heic => CreateHeic(SampleAspectRatio.Square);
        [CatalogProvider]
        private static Jpeg2000ImageDecoder Jpeg2000 => CreateJpeg2000(SampleAspectRatio.Square);
        [CatalogProvider]
        private static SvgImageDecoder Svg => CreateSvg();

        [CatalogProvider]
        private Jbig2ImageDecoder? Jbig2 => stillImagesOnly ? null : CreateJbig2(SampleAspectRatio.Square);
        [CatalogProvider]
        private TgsImageDecoder? Tgs => stillImagesOnly ? null : CreateTgs();
        [CatalogProvider]
        private MeshImageDecoder? Mesh => stillImagesOnly ? null : new();
        [CatalogProvider]
        private CompoundOfficeImageDecoder? CompoundOffice => stillImagesOnly ? null : new(DocumentReaderOptions(), renderOptions: DocumentRenderOptions());
        [CatalogProvider]
        private RtfImageDecoder? Rtf => stillImagesOnly ? null : new(DocumentReaderOptions(), renderOptions: DocumentRenderOptions());
        [CatalogProvider]
        private OpenDocumentImageDecoder? OpenDocument => stillImagesOnly ? null : new(DocumentReaderOptions(), renderOptions: DocumentRenderOptions());
        [CatalogProvider]
        private PdfImageDecoder? Pdf => stillImagesOnly ? null : new(ImageDefaults.PdfReaderOptions, ImageDefaults.PdfRenderOptions);
        [CatalogProvider]
        private OpenXmlImageDecoder? OpenXml => stillImagesOnly ? null : new(
        [
            new WordPageDecoder(DocumentReaderOptions(), renderOptions: DocumentRenderOptions()),
            new PresentationPageDecoder(new() { Package = ImageDefaults.PackageOptions }, new()
            {
                MaximumSamples = ImageDefaults.MaximumRgbaPixels,
                MaximumImagePixels = ImageDefaults.MaximumRgbaPixels,
                ImageColorResolver = SdrPreviewColorPolicy.Resolve
            }),
            new ThreeMfPageDecoder()
        ], ImageDefaults.PackageOptions);

        private static WordReaderOptions DocumentReaderOptions() => new()
        {
            Package = ImageDefaults.PackageOptions,
            DefaultPageSize = WordPageSize.A4
        };

        private static WordRenderOptions DocumentRenderOptions() => new()
        {
            MaximumSamples = ImageDefaults.MaximumRgbaPixels,
            MaximumImagePixels = ImageDefaults.MaximumRgbaPixels,
            ImageColorResolver = SdrPreviewColorPolicy.Resolve
        };

        public static TgsImageDecoder CreateTgs(int? width = null) => new(new()
        {
            MaximumInputBytes = ImageDefaults.MaximumBufferLength,
            MaximumJsonBytes = ImageDefaults.MaximumBufferLength
        }, ImageDefaults.DrawingOptions(width));

        public static SvgImageDecoder CreateSvg(int? width = null)
        {
            SvgReaderOptions reader = new()
            {
                StaticPreview = true,
                MaximumInputBytes = ImageDefaults.MaximumBufferLength,
                MaximumImagePixels = ImageDefaults.MaximumRgbaPixels,
                ImageColorResolver = SdrPreviewColorPolicy.Resolve
            };
            return new SvgImageDecoder(reader, ImageDefaults.DrawingOptions(width));
        }

        public static HeicImageDecoder CreateHeic(SampleAspectRatio aspect) => new(aspect,
            new HeicDecodeOptions(maxInputBytes: ImageDefaults.MaximumBufferLength, maxPixels: ImageDefaults.MaximumRgbaPixels));
        public static Jpeg2000ImageDecoder CreateJpeg2000(SampleAspectRatio aspect) => new(aspect, new()
        {
            MaximumEncodedBytes = ImageDefaults.MaximumBufferLength,
            MaximumPixels = ImageDefaults.MaximumRgbaPixels,
            MaximumWorkingBytes = long.MaxValue
        });
        public static Jbig2ImageDecoder CreateJbig2(SampleAspectRatio aspect) => new(aspect, new()
        {
            MaximumEncodedBytes = ImageDefaults.MaximumBufferLength,
            MaximumPixels = ImageDefaults.MaximumRgbaPixels,
            MaximumDecodedPixels = long.MaxValue,
            MaximumWorkingBytes = long.MaxValue
        });
    }
}
