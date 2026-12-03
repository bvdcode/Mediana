// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Pdf;

namespace Mediana.Tests
{
    public class PdfPageGroupTests
    {
        [Fact]
        public Task PageGroupIsIsolatedAndCompositedOverTheOutputMedium() => PdfPageGroupTestInput.VerifyAsync();

        [Theory]
        [InlineData("/Group << /S /Transparency /K true >>")]
        [InlineData("/Group << /S /Transparency /CS [/Lab << /WhitePoint [0.95047 1 1.08883] >>] >>")]
        public async Task UnsupportedGroupSemanticsRemainExplicit(string group)
        {
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(PdfPageGroupTestInput.Create(group)));
            Assert.Throws<NotSupportedException>(() => PdfRenderer.Render(document, 1));
        }

        [Fact]
        public async Task CmykTransparencyReportsItsRgbPreviewComposition()
        {
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(PdfPageGroupTestInput.Create(
                "/Group << /S /Transparency /CS /DeviceCMYK >>")));
            List<string> warnings = [];
            using Mediana.Drawing.PixelBuffer image = PdfRenderer.Render(document, 1, new() { WarningHandler = warnings.Add });
            Assert.Contains(warnings, message => message.Contains("CMYK transparency", StringComparison.Ordinal));
        }
    }
}
