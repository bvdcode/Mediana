// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Pdf;
using Mediana.Drawing;
using Mediana.Drawing.Fonts;
using Mediana.Core;

namespace Mediana.Tests
{
    public class PdfFontResolverTests
    {
        private static PdfReaderOptions Fonts => new() { Text = new() { FontResolver = _ => BundledFontPrograms.GetFont("Canada1500") } };
        private static PdfRenderOptions Render => new() { Dpi = 72, Supersampling = 1 };

        [Fact]
        public async Task UnembeddedFontUsesDefaultFallbackAndAllowsStrictOptOut()
        {
            byte[] input = Simple("BT /F 20 Tf 10 40 Td (Hello) Tj ET");
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(input));
            using PdfPage page = document.GetPage(1);
            Assert.Empty(page.UnsupportedFeatures);
            Assert.Contains(page.Warnings, warning => warning.Contains("font", StringComparison.OrdinalIgnoreCase));
            using PixelBuffer image = PdfRenderer.Render(page, Render);
            Assert.Contains(image.Pixels.ToArray(), value => value == 0);

            PdfReaderOptions strictOptions = new() { Text = new() };
            using PdfDocument strict = await PdfReader.ReadAsync(new MemoryStream(input), strictOptions);
            Assert.Throws<NotSupportedException>(() => PdfRenderer.Render(strict, 1, Render));
        }

        [Fact]
        public async Task DeclaredAdvancesRemainAuthoritativeWithAProvidedFont()
        {
            const string widths = "/FirstChar 65 /LastChar 65 /Widths [2000]";
            using PdfDocument actual = await PdfReader.ReadAsync(new MemoryStream(Simple("BT /F 10 Tf 10 40 Td (AA) Tj ET", widths)), Fonts);
            using PdfDocument expected = await PdfReader.ReadAsync(new MemoryStream(Simple("BT /F 10 Tf 10 40 Td (A) Tj 20 0 Td (A) Tj ET", widths)), Fonts);
            using PixelBuffer image = PdfRenderer.Render(actual, 1, Render);
            using PixelBuffer reference = PdfRenderer.Render(expected, 1, Render);
            Assert.Equal(reference.Pixels.ToArray(), image.Pixels.ToArray());
        }

        [Theory]
        [InlineData("<0001> <0002> <0410>", "<00010002>", false)]
        [InlineData("<0000> <FFFF> <0000>", "<04100411>", true)]
        public async Task CompositeFontsUseToUnicodeAndWarnOnRecoveredRanges(string range, string text, bool recovered)
        {
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(Composite(range, text)), Fonts);
            using PdfPage page = document.GetPage(1);
            Assert.Empty(page.UnsupportedFeatures);
            Assert.Equal(recovered, page.Warnings.Any(warning => warning.Contains("byte boundary", StringComparison.Ordinal)));
            using PixelBuffer image = PdfRenderer.Render(page, Render);
            Assert.Contains(image.Pixels.ToArray(), value => value == 0);
        }

        [Fact]
        public async Task MissingMappingsUseNumericFallbackAndCanRemainStrict()
        {
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(Composite("<0001> <0002> <0410>", "<0410>")), Fonts);
            using PdfPage page = document.GetPage(1);
            Assert.Empty(page.UnsupportedFeatures);
            using PixelBuffer image = PdfRenderer.Render(page, Render);
            Assert.Contains(image.Pixels.ToArray(), value => value == 0);

            PdfReaderOptions strictOptions = new() { Text = new() };
            using PdfDocument strict = await PdfReader.ReadAsync(new MemoryStream(Composite("<0001> <0002> <0410>", "<0410>")), strictOptions);
            Assert.Throws<NotSupportedException>(() => PdfRenderer.Render(strict, 1, Render));
        }

        [Fact]
        public async Task CompatibleModeIgnoresToUnicodeMappingsOutsideTheirCodeSpace()
        {
            byte[] input = Composite("<0001> <0001> <0410>", "<0001>", space: "<0000> <0000>");
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(input), Fonts);
            using PdfPage page = document.GetPage(1);
            Assert.Contains(page.Warnings, warning => warning.Contains("outside its code space", StringComparison.Ordinal));
            Assert.Contains(page.UnsupportedFeatures, feature => feature.Contains("Unmapped PDF glyph", StringComparison.Ordinal));
            PdfRenderOptions partialRender = Render with { AllowPartialRendering = true };
            using PixelBuffer image = PdfRenderer.Render(page, partialRender);
            Assert.Contains(image.Pixels.ToArray(), value => value == 0);

            PdfReaderOptions strictOptions = Fonts with { ValidationMode = MediaValidationMode.Strict };
            using PdfDocument strict = await PdfReader.ReadAsync(new MemoryStream(input), strictOptions);
            Assert.Throws<InvalidDataException>(() => PdfRenderer.Render(strict, 1, Render));
        }

        [Fact]
        public async Task ResolvedFontProgramsAreOwnedByTheDetachedPage()
        {
            byte[] program = BundledFontPrograms.GetFont("Canada1500").ToArray();
            PdfReaderOptions options = new() { Text = new() { FontResolver = _ => program } };
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(Simple("BT /F 20 Tf 10 40 Td (A) Tj ET")), options);
            using PdfPage page = document.GetPage(1);
            Array.Clear(program);
            document.Dispose();
            using PixelBuffer image = PdfRenderer.Render(page, Render);
            Assert.Contains(image.Pixels.ToArray(), value => value == 0);
        }

        [Fact]
        public async Task LargeRecoveredMappingsRespectTheOperationLimit()
        {
            PdfReaderOptions options = Fonts with { MaximumOperations = 1000 };
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(Composite("<0000> <FFFF> <0000>", "<0410>")), options);
            Assert.Throws<InvalidDataException>(() => PdfRenderer.Render(document, 1, Render));
        }

        [Fact]
        public Task PublicImageIntegrationReceivesWarningsThroughTheRequest() =>
            PdfNonPaintingAnnotationTestInput.VerifyFontIntegrationAsync();

        [Fact]
        public async Task ExpandedCidWidthsRespectThePageOperationLimit()
        {
            PdfReaderOptions options = Fonts with { MaximumOperations = 10000 };
            byte[] input = Composite("<0001> <0002> <0410>", "<0001>", "/W [0 65535 1000]", "<0001> <0002>");
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(input), options);
            Assert.Throws<InvalidDataException>(() => PdfRenderer.Render(document, 1, Render));
            Assert.Throws<InvalidDataException>(() => document.ReadText().ToArray());
        }

        [Theory]
        [InlineData("/W [1 [8 0 R 8 0 R 8 0 R]]")]
        [InlineData("/W [1 3 8 0 R]")]
        public void IndirectCidAdvancesMatchDirectWidthsForTextAndRendering(string widths)
        {
            const string Range = "<0001> <0003> <0041>";
            const string Text = "<0001> Tj <0002> Tj 1 0 0 1 15 40 Tm <0003>";
            using PdfDocument document = PdfReader.Open(Composite(Range, Text, widths), Fonts);
            using PdfDocument reference = PdfReader.Open(Composite(Range, Text, "/W [1 3 500]"), Fonts);
            Assert.Equal("ACB", Assert.Single(document.ReadText()).Text);
            using PixelBuffer pixels = PdfRenderer.Render(document, 1, Render);
            using PixelBuffer expected = PdfRenderer.Render(reference, 1, Render);
            Assert.Equal(expected.Pixels.ToArray(), pixels.Pixels.ToArray());
        }

        [Fact]
        public async Task TransientFontProgramsDoNotAccumulateAcrossRepeatedPageInterpretation()
        {
            ReadOnlyMemory<byte> program = BundledFontPrograms.GetFont("Canada1500");
            PdfReaderOptions options = new() { Text = new() { FontResolver = _ => program }, MaximumDecodedBytes = program.Length + 1024 };
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(Simple("BT /F 10 Tf 10 40 Td (A) Tj ET")), options);
            using PixelBuffer first = PdfRenderer.Render(document, 1, Render);
            using PixelBuffer second = PdfRenderer.Render(document, 1, Render);
            Assert.Equal(first.Pixels.ToArray(), second.Pixels.ToArray());
        }

        private static byte[] Simple(string content, string entries = "") => PdfTestDocument.Create(content,
            resources: "/Font << /F 5 0 R >>", extraObjects: PdfTestDocument.Bytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica " + entries + " >>"));

        private static byte[] Composite(string range, string text, string widths = "", string space = "<0000> <FFFF>") => PdfTestDocument.Create("BT /F 20 Tf 10 40 Td " + text + " Tj ET",
            resources: "/Font << /F 5 0 R >>", extraObjects:
            [PdfTestDocument.Bytes("<< /Type /Font /Subtype /Type0 /BaseFont /Arial /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 7 0 R >>"),
            PdfTestDocument.Bytes("<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Arial /DW 1000 " + widths + " >>"),
            PdfTestDocument.Stream(PdfTestDocument.Bytes("begincmap 1 begincodespacerange " + space + " endcodespacerange 1 beginbfrange "
                + range + " endbfrange endcmap")), PdfTestDocument.Bytes("500")]);
    }
}
