// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Png;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Documents.OpenDocument;
using Mediana.Documents.OpenXml;
using Mediana.Documents.Word;
using Mediana.Drawing;
using Mediana.Images.Tgs;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class LegacyDocumentPreviewTests
    {
        [Fact]
        public async Task RichTextSelectsWordAndRendersFormattedUnicode()
        {
            byte[] input = "{\\rtf1\\ansi{\\fonttbl{\\f0 Liberation Serif;}}\\deff0\\f0\\uc1 Hi \\u8212? \\b world\\b0.}"u8.ToArray();
            RtfImageDecoder decoder = new(layoutOptions: new() { Text = new() { SubstituteMissingFonts = true } }, renderOptions: new() { Dpi = 72, Supersampling = 1 });
            Assert.True(decoder.CanDecode(input));
            Assert.False(new TgsImageDecoder().CanDecode(input));
            Assert.True(new TgsImageDecoder().CanDecode("{\n \"v\":\"5.7.0\"}"u8));
            WordDocument document = RtfReader.Read(input);
            WordParagraph paragraph = Assert.IsType<WordParagraph>(Assert.Single(Assert.Single(document.Sections).Blocks));
            Assert.Equal("Hi — world.", string.Concat(paragraph.Content.OfType<WordText>().Select(run => run.Text)));
            Assert.Contains(paragraph.Content.OfType<WordText>(), run => run.Text == "world" && run.Format.Bold);
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            using (VideoFrame page = await decoder.DecodeAsync(input, new(), allocator))
            { Assert.True(page.Data.Span.Contains((byte)0)); }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task RichTextPicturesUseSharedDecodersAndPreserveTheDeclaredSize()
        {
            using PixelBuffer source = new(2, 2);
            source.Clear(new(255, 0, 0));
            using VideoFrame frame = source.PublishVideoFrame();
            using MediaBuffer png = PngEncoder.Encode(frame, new(100_000));
            byte[] input = Encoding.ASCII.GetBytes("{\\rtf1{\\pict\\pngblip\\picw2\\pich2\\picwgoal400\\pichgoal200 "
                + Convert.ToHexString(png.Memory.Span) + "}}");
            WordDocument document = RtfReader.Read(input);
            WordParagraph paragraph = Assert.IsType<WordParagraph>(Assert.Single(Assert.Single(document.Sections).Blocks));
            WordPicture picture = Assert.IsType<WordPicture>(Assert.Single(paragraph.Content));
            Assert.Equal(20, picture.Width);
            Assert.Equal(10, picture.Height);
            Assert.Equal(png.Memory.ToArray(), picture.Encoded.GetValueOrDefault().ToArray());
            WordLayoutOptions layout = new() { Text = new() { SubstituteMissingFonts = true } };
            using PixelBuffer page = await WordRenderer.RenderAsync(document, 1, new() { Dpi = 72, Supersampling = 1 }, layout);
            Assert.Equal(new Rgba32(255, 0, 0), page[95, 81]);
        }

        [Fact]
        public async Task OpenDocumentPackageSelectsItsOwnDecoderAndRendersRequestedSlide()
        {
            byte[] input = PresentationPackage();
            OpenDocumentImageDecoder decoder = new(renderOptions: new() { Dpi = 72, Supersampling = 1 });
            Assert.True(decoder.CanDecode(input.AsSpan(0, decoder.ProbeLength)));
            Assert.False(new OpenXmlImageDecoder([new WordPageDecoder()]).CanDecode(input.AsSpan(0, decoder.ProbeLength)));
            Assert.Equal("odp", (await decoder.ReadInfoAsync(input)).FormatId);
            MediaBufferAllocator allocator = new(64 * 1024);
            using (VideoFrame page = await decoder.DecodeAsync(input, new() { PageIndex = 1 }, allocator))
            {
                Assert.Equal(72, page.Format.Width);
                Assert.Equal(72, page.Format.Height);
                Assert.Equal(new byte[] { 0, 0, 255, 255 }, page.GetRow(0, 15).Slice(15 * 4, 4).ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await decoder.DecodeAsync(input, new() { PageIndex = 2 }, allocator));
        }

        private static byte[] PresentationPackage()
        {
            using MemoryStream bytes = new();
            using (ZipArchive package = new(bytes, ZipArchiveMode.Create, true))
            {
                Put("mimetype", "application/vnd.oasis.opendocument.presentation"u8, CompressionLevel.NoCompression);
                Put("META-INF/manifest.xml",
                    "<manifest:manifest xmlns:manifest='urn:oasis:names:tc:opendocument:xmlns:manifest:1.0'/>"u8);
                Put("content.xml", """
                    <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
                        xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0"
                        xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0" xmlns:fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0">
                        <office:automatic-styles>
                            <style:page-layout style:name="page"><style:page-layout-properties fo:page-width="72pt" fo:page-height="72pt"/></style:page-layout>
                            <style:style style:name="blue" style:family="graphic"><style:graphic-properties draw:fill="solid" draw:fill-color="#0000ff" draw:stroke="none"/></style:style>
                        </office:automatic-styles>
                        <office:master-styles><style:master-page style:name="master" style:page-layout-name="page"/></office:master-styles>
                        <office:body><office:presentation>
                            <draw:page draw:master-page-name="master"/>
                            <draw:page draw:master-page-name="master">
                                <draw:rect draw:style-name="blue" svg:x="10pt" svg:y="10pt" svg:width="20pt" svg:height="20pt"/>
                            </draw:page>
                        </office:presentation></office:body>
                    </office:document-content>
                    """u8);

                void Put(string path, ReadOnlySpan<byte> data, CompressionLevel compression = CompressionLevel.Optimal)
                {
                    using Stream entry = package.CreateEntry(path, compression).Open();
                    entry.Write(data);
                }
            }
            return bytes.ToArray();
        }
    }
}
