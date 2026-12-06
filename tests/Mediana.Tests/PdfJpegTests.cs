// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Codecs.Jpeg;
using Mediana.Core.Video;
using Mediana.Documents.Pdf;
using Mediana.Drawing;

namespace Mediana.Tests
{
    public class PdfJpegTests
    {
        [Theory]
        [InlineData("", 0, 17, 36)]
        [InlineData("/Decode [1 0 1 0 1 0 1 0]", 138, 118, 96)]
        public async Task CmykAdobeMarkerDoesNotReplaceThePdfDecodeArray(string decode, byte red, byte green, byte blue)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Raster", "cmyk-adobe.jpg");
            byte[] jpeg = await File.ReadAllBytesAsync(path);
            byte[] image = PdfTestDocument.Stream(jpeg,
                "/Type /XObject /Subtype /Image /Width 37 /Height 29 /BitsPerComponent 8 /ColorSpace /DeviceCMYK /Filter /DCTDecode " + decode);
            using PdfDocument document = PdfReader.Open(PdfTestDocument.Create("/I Do", resources: "/XObject << /I 5 0 R >>", extraObjects: image));
            using PdfPage page = document.GetPage(1);
            byte[] pixel = Assert.Single(page.Images).Pixels[..4].ToArray();
            Assert.InRange(pixel[0], red - 1, red + 1);
            Assert.InRange(pixel[1], green - 1, green + 1);
            Assert.InRange(pixel[2], blue - 1, blue + 1);
            Assert.Equal(255, pixel[3]);
        }

        [Theory]
        [InlineData(0, 0, true)]
        [InlineData(1, 0, true)]
        [InlineData(2, 0, true)]
        [InlineData(3, 0, false)]
        [InlineData(2, 1, false)]
        public async Task PdfJpegAcceptsOnlyBoundedZeroPaddingAfterEoi(int padding, byte lastByte, bool accepted)
        {
            byte[] jpeg = [.. JpegTestData.Image(), .. new byte[padding]];
            if (padding > 0)
            {
                jpeg[^1] = lastByte;
                await Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await new JpegImageDecoder(new() { ValidationMode = MediaValidationMode.Strict }).DecodeAsync(jpeg, new(), new(4096)));
            }

            byte[] xobject = PdfTestDocument.Stream(jpeg,
                "/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray /Filter /DCTDecode");
            byte[] pdf = PdfTestDocument.Create("200 0 0 100 0 0 cm /I Do", resources: "/XObject << /I 5 0 R >>", extraObjects: xobject);
            using MemoryStream source = new(pdf);
            using PdfDocument document = await PdfReader.ReadAsync(source, new() { AllowTrailingJpegData = false });
            if (!accepted)
            {
                Assert.Throws<InvalidDataException>(() => document.GetPage(1));
                return;
            }

            PdfPage page = document.GetPage(1);
            Assert.Equal(new byte[] { 128, 128, 128, 255 }, Assert.Single(page.Images).Pixels.ToArray());
            if (padding == 0) { Assert.Empty(page.Warnings); }
            else { Assert.Equal("Ignored zero padding after JPEG EOI.", Assert.Single(page.Warnings)); }

            using PixelBuffer pixels = PdfRenderer.Render(page, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new byte[] { 128, 128, 128, 255 }, pixels.Pixels.Span[..4].ToArray());
            List<string> warnings = [];
            JpegImageDecoder decoder = new(new() { AllowTrailingZeroPadding = true });
            using VideoFrame decoded = await decoder.DecodeAsync(jpeg, new() { MaximumPixels = 1, WarningHandler = warnings.Add }, new(4096));
            Assert.Equal(page.Images[0].Pixels.ToArray(), decoded.Data.ToArray());
            Assert.Equal(page.Warnings, warnings);
        }

        [Fact]
        public void CompatibilityIgnoresAfterEoiOnlyAfterCompleteJpegDecoding()
        {
            byte[] jpeg = JpegTestData.Image();
            byte[] withTail = [.. jpeg, 0, 0x51, 0xff, 0xd8, 0, 0xff, 0xd9];
            string dictionary = "/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray /Filter /DCTDecode";
            byte[] clean = PdfTestDocument.Create("/I Do", resources: "/XObject << /I 5 0 R >>", extraObjects: PdfTestDocument.Stream(jpeg, dictionary));
            byte[] trailing = PdfTestDocument.Create("/I Do", resources: "/XObject << /I 5 0 R >>", extraObjects: PdfTestDocument.Stream(withTail, dictionary));
            byte[] incomplete = PdfTestDocument.Create("/I Do", resources: "/XObject << /I 5 0 R >>",
                extraObjects: PdfTestDocument.Stream([.. jpeg[..^2], 0x51], dictionary));

            using PdfDocument strict = PdfReader.Open(trailing, new() { ValidationMode = MediaValidationMode.Strict });
            Assert.Throws<InvalidDataException>(() => strict.GetPage(1));
            PdfReaderOptions compatibility = new();
            using PdfDocument reference = PdfReader.Open(clean, compatibility);
            using PdfDocument preview = PdfReader.Open(trailing, compatibility);
            using PdfPage expected = reference.GetPage(1);
            using PdfPage actual = preview.GetPage(1);
            Assert.Equal(expected.Images[0].Pixels.ToArray(), actual.Images[0].Pixels.ToArray());
            Assert.Empty(expected.Warnings);
            Assert.Equal("Ignored bytes after JPEG EOI in a PDF image.", Assert.Single(actual.Warnings));
            using PdfDocument truncated = PdfReader.Open(incomplete, compatibility);
            Assert.Throws<InvalidDataException>(() => truncated.GetPage(1));
        }

        [Fact]
        public Task OriginalImageAndDetachedPagePixelsMatchIndependentDecoders() => PdfJpegTestInput.VerifyCorpusAsync(Path.Combine(AppContext.BaseDirectory, "Data", "PdfJpeg"));
        [Fact]
        public Task DictionaryPayloadAndTransformValidationRejectMalformedImages() => PdfJpegTestInput.VerifyInvalidAsync();
        [Fact]
        public Task ExactCombinedImageWorkspaceBudgetAndReusedImagesArePreserved() => PdfJpegTestInput.VerifyLimitsAndReuseAsync();
        [Fact]
        public Task PdfJpegDoesNotAllocateASecondCompleteRgbaImage() => PdfJpegTestInput.VerifyAllocationAsync(Path.Combine(AppContext.BaseDirectory, "Data", "PdfJpeg"));
        [Fact]
        public Task IndirectColorKeyAndExplicitImageMasksApplyBeforeDecodeMapping() => PdfJpegTestInput.VerifyMaskReferencesAsync();
    }
}
