// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Pdf;
using Mediana.Drawing;

namespace Mediana.Tests
{
    public class PdfType3Tests
    {
        [Fact]
        public async Task GlyphStreamsPreserveMetricsColorsAndState() => await PdfType3TestInput.VerifyPaintingAsync();

        [Theory]
        [InlineData("0.001", "500", "500 0 d0 0 0 100 1000 re f")]
        [InlineData("0.001", "7 0 R", "500 0 d0 0 0 100 1000 re f")]
        [InlineData("1", "0.5", "0.5 0 d0 0 0 0.1 1 re f")]
        [InlineData("8 0 R", "0.5", "0.5 0 d0 0 0 0.1 1 re f")]
        public void TextAndRenderingUseTheSameGlyphAdvances(string scale, string width, string glyph)
        {
            byte[] font = PdfTestDocument.Bytes($"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [{scale} 0 0 {scale} 0 0] "
                + "/CharProcs << /A 6 0 R /B 6 0 R /C 6 0 R >> /Encoding << /Differences [65 /A /B /C] >> "
                + $"/FirstChar 65 /LastChar 67 /Widths [{width} {width} {width}] >>");
            byte[] data = PdfTestDocument.Create("BT /F 20 Tf 10 20 Td (A) Tj (B) Tj 1 0 0 1 15 20 Tm (C) Tj ET",
                resources: "/Font << /F 5 0 R >>",
                extraObjects: [font, PdfTestDocument.Stream(PdfTestDocument.Bytes(glyph)), PdfTestDocument.Bytes("500"), PdfTestDocument.Bytes("1")]);
            using PdfDocument document = PdfReader.Open(data);
            using PdfPage page = document.GetPage(1);
            using PixelBuffer pixels = PdfRenderer.Render(page, new() { Dpi = 72, Supersampling = 1 });
            Assert.Empty(page.UnsupportedFeatures);
            Assert.Equal(new Rgba32(0, 0, 0), pixels[10, 70]);
            Assert.Equal(new Rgba32(0, 0, 0), pixels[15, 70]);
            Assert.Equal(new Rgba32(0, 0, 0), pixels[20, 70]);
            Assert.Equal("ACB", Assert.Single(document.ReadText()).Text);
        }

        [Fact]
        public void TextMetricsDoNotExecuteGlyphPrograms()
        {
            using PdfDocument document = PdfReader.Open(PdfType3TestInput.Create("500 1 d0"));
            Assert.Equal("AA", Assert.Single(document.ReadText()).Text);
            Assert.Throws<InvalidDataException>(() => document.GetPage(1));
        }

        [Theory]
        [InlineData("0 0 500 1000 re f")]
        [InlineData("500 1 d0")]
        [InlineData("500 0 d0 500 0 d0")]
        [InlineData("500 0 d0 q")]
        public async Task InvalidGlyphProgramsAreRejected(string glyph)
        {
            using MemoryStream input = new(PdfType3TestInput.Create(glyph));
            using PdfDocument document = await PdfReader.ReadAsync(input);
            Assert.Throws<InvalidDataException>(() => document.GetPage(1));
        }

        [Fact]
        public async Task GlyphOperationsRemainBounded()
        {
            using MemoryStream input = new(PdfType3TestInput.Create("500 0 d0 0 0 500 1000 re f"));
            using PdfDocument document = await PdfReader.ReadAsync(input, new() { MaximumOperations = 8 });
            Assert.Throws<InvalidDataException>(() => document.GetPage(1));
        }
    }
}
