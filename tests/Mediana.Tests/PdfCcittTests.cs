// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Pdf;
using Mediana.Drawing;

namespace Mediana.Tests
{
    public class PdfCcittTests
    {
        [Theory]
        [InlineData(false, 255)]
        [InlineData(true, 0)]
        public async Task GroupFourImageAppliesBlackIsOne(bool blackIsOne, byte value)
        {
            byte[] data = [0x80, 0x08, 0, 0x80];
            using MemoryStream source = new(WithImage(data, blackIsOne ? "/BlackIs1 true" : ""));
            using PdfDocument document = await PdfReader.ReadAsync(source);
            PdfPage page = document.GetPage(1);
            byte[] expected = [value, value, value, 255];
            Assert.Equal(expected, Assert.Single(page.Images).Pixels.ToArray());
            using PixelBuffer pixels = PdfRenderer.Render(page, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(expected, pixels.Pixels.Span[..4].ToArray());
        }

        [Theory]
        [InlineData("/EndOfBlock false /Rows 1", true)]
        [InlineData("", false)]
        [InlineData("/EndOfBlock false /Rows 2", false)]
        public async Task GroupFourImageValidatesDeclaredEndAndRows(string parameters, bool accepted)
        {
            using MemoryStream source = new(WithImage([0x80], parameters));
            using PdfDocument document = await PdfReader.ReadAsync(source);
            if (accepted) { Assert.Single(document.GetPage(1).Images); }
            else { Assert.Throws<InvalidDataException>(() => document.GetPage(1)); }
        }

        private static byte[] WithImage(byte[] data, string parameters)
        {
            byte[] image = PdfTestDocument.Stream(data, "/Type /XObject /Subtype /Image /Width 1 /Height 1 "
                + "/BitsPerComponent 1 /ColorSpace /DeviceGray /Filter /CCITTFaxDecode /DecodeParms << /K -1 /Columns 1 "
                + parameters + " >>");
            return PdfTestDocument.Create("200 0 0 100 0 0 cm /I Do", resources: "/XObject << /I 5 0 R >>", extraObjects: image);
        }
    }
}
