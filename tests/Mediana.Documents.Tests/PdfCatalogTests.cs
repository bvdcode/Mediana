// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Pdf;
using Mediana.Drawing;
using Mediana.Tests;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class PdfCatalogTests
    {
        [Fact]
        public void CatalogTypeCanBeAnIndirectName()
        {
            using PdfDocument document = PdfReader.Open(PdfTextTestData.Build([
                "<< /Type 5 0 R /Pages 2 0 R >>",
                "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources << >> /Contents 4 0 R >>",
                PdfTextTestData.Stream("0 0 1 rg 0 0 100 100 re f"),
                "/Catalog"
            ]));
            using PixelBuffer page = PdfRenderer.Render(document, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(0, 0, 255), page[50, 50]);
        }
    }
}
