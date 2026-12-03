// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Pdf;
using Mediana.Drawing;

namespace Mediana.Tests
{
    public class PdfGroupColorTests
    {
        private const string Calibration = "<< /WhitePoint [0.95047 1 1.08883] >>";

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CalRgbFormUsesItsDeclaredColorSpaceForPreview(bool named)
        {
            string declaration = "[/CalRGB " + Calibration + "]";
            string resources = named ? "/Resources << /ColorSpace << /Calibrated " + declaration + " >> >>" : "/Resources << >>";
            string selected = named ? "/Calibrated" : declaration;
            byte[] form = PdfTestDocument.Stream(PdfTestDocument.Bytes("1 0 0 rg 0 0 40 40 re f"),
                "/Subtype /Form /BBox [0 0 40 40] " + resources + " /Group << /S /Transparency /I true /CS " + selected + " >>");
            using PdfDocument document = PdfReader.Open(PdfTestDocument.Create("/F Do",
                resources: "/XObject << /F 5 0 R >>", extraObjects: form));
            using PdfPage page = document.GetPage(1);
            Assert.Equal("PDF CalRGB transparency uses display-space preview compositing.", Assert.Single(page.Warnings));
            using PixelBuffer pixels = PdfRenderer.Render(page, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(255, 0, 0), pixels[20, 80]);
        }

        [Fact]
        public void CalGrayPageMakesTheCompositeNeutral()
        {
            using PdfDocument document = PdfReader.Open(PdfTestDocument.Create("1 0 0 rg 0 0 100 100 re f",
                pageEntries: "/Group << /S /Transparency /CS [/CalGray " + Calibration + "] >>"));
            using PdfPage page = document.GetPage(1);
            using PixelBuffer pixels = PdfRenderer.Render(page, new() { Dpi = 72, Supersampling = 1 });
            Rgba32 color = pixels[50, 50];
            Assert.InRange(color.R, 1, 254);
            Assert.Equal(color.R, color.G);
            Assert.Equal(color.G, color.B);
        }

        [Fact]
        public void InvalidCalibrationsDoNotBypassGroupValidation()
        {
            using PdfDocument document = PdfReader.Open(PdfTestDocument.Create("0 0 40 40 re f",
                pageEntries: "/Group << /S /Transparency /CS [/CalRGB << /WhitePoint [1 0 1] >>] >>"));
            Assert.Throws<InvalidDataException>(() => document.GetPage(1));
        }
    }
}
