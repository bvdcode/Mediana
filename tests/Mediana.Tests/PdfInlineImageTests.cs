// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Pdf;
using Mediana.Drawing;
using System.IO.Compression;
using System.Text;

namespace Mediana.Tests
{
    public class PdfInlineImageTests
    {
        [Theory]
        [InlineData("")]
        [InlineData("/F /Fl")]
        [InlineData("/F /RL")]
        [InlineData("/F /LZW")]
        [InlineData("/F /AHx")]
        public void ImageBytesThatLookLikeEiDoNotTerminateTheContent(string filter)
        {
            byte[] samples = [32, 69, 73, 32, 255, 0];
            byte[] encoded = filter switch
            {
                "" => samples,
                "/F /Fl" => Zlib(samples),
                "/F /RL" => [5, .. samples, 128],
                "/F /LZW" => LzwLiterals(samples, 1),
                "/F /AHx" => Encoding.ASCII.GetBytes(Convert.ToHexString(samples) + ">"),
                _ => throw new ArgumentOutOfRangeException(nameof(filter))
            };
            string content = "q 40 0 0 20 0 0 cm BI /W 2 /H 1 /CS /Color /BPC 8 " + filter + " ID "
                + Encoding.Latin1.GetString(encoded) + "\nEI Q\n0 0 1 rg 40 0 20 20 re f";
            const string colors = "/ColorSpace << /Color /DeviceRGB >>";
            byte[] font = PdfTestDocument.Bytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
            using PdfDocument text = PdfReader.Open(PdfTestDocument.Create(content + "\nBT /T 10 Tf 70 40 Td (After image) Tj ET",
                resources: colors + " /Font << /T 5 0 R >>", extraObjects: font));
            Assert.Equal("After image", Assert.Single(text.ReadText()).Text);
            using PdfDocument document = PdfReader.Open(PdfTestDocument.Create(content, resources: colors));
            using PdfPage page = document.GetPage(1);
            Assert.Equal(new byte[] { 32, 69, 73, 255, 32, 255, 0, 255 }, Assert.Single(page.Images).Pixels.ToArray());
            using PixelBuffer output = PdfRenderer.Render(page, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(0, 0, 255), output[50, 90]);
        }

        [Fact]
        public void InlineJpegUsesItsMarkerBoundariesAndCanPaintInAForm()
        {
            byte[] original = JpegTestData.Image();
            byte[] jpeg = [.. original[..2], 0xff, 0xe2, 0, 6, .. " EI "u8, .. original[2..]];
            string content = "q 10 0 0 10 0 0 cm BI /W 1 /H 1 /CS /G /BPC 8 /F /DCT ID " + Encoding.Latin1.GetString(jpeg) + "\nEI Q";
            byte[] form = PdfTestDocument.Stream(PdfTestDocument.Bytes(content), "/Type /XObject /Subtype /Form /BBox [0 0 10 10] /Resources << >>");
            using PdfDocument document = PdfReader.Open(PdfTestDocument.Create("/F Do", resources: "/XObject << /F 5 0 R >>", extraObjects: form));
            using PdfPage page = document.GetPage(1);
            Assert.Equal(new byte[] { 128, 128, 128, 255 }, Assert.Single(page.Images).Pixels.ToArray());
        }

        [Fact]
        public void InlineGroup4StencilUsesCurrentColorAndPreservesNextOperator()
        {
            byte[] fax = [0x80, 0x08, 0x00, 0x80];
            string content = "1 0 0 rg q 30 0 0 10 0 0 cm BI /W 8 /H 1 /IM true /D [1 0] /F /CCF /DP << /K -1 /Columns 8 >> ID "
                + Encoding.Latin1.GetString(fax) + "\nEI Q 0 0 1 rg 30 0 10 10 re f";
            using PdfDocument document = PdfReader.Open(PdfTestDocument.Create(content));
            using PdfPage page = document.GetPage(1);
            using PixelBuffer output = PdfRenderer.Render(page, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(255, 0, 0), output[15, 95]);
            Assert.Equal(new Rgba32(0, 0, 255), output[35, 95]);
        }

        [Theory]
        [InlineData("EIq")]
        [InlineData("EMC")]
        public void InvalidInlineTerminatorIsRejected(string tail)
        {
            using PdfDocument document = PdfReader.Open(PdfTestDocument.Create("BI /W 1 /H 1 /BPC 8 /CS /G ID A " + tail));
            Assert.Throws<InvalidDataException>(() => document.GetPage(1));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void InlineLzwReadsAcrossTheEarlyChangeBoundary(int earlyChange)
        {
            byte[] samples = Enumerable.Range(0, 300).Select(index => (byte)index).ToArray();
            string content = $"BI /W 300 /H 1 /CS /G /BPC 8 /F /LZW /DP << /EarlyChange {earlyChange} >> ID "
                + Encoding.Latin1.GetString(LzwLiterals(samples, earlyChange)) + "\nEI";
            using PdfDocument document = PdfReader.Open(PdfTestDocument.Create(content));
            using PdfPage page = document.GetPage(1);
            byte[] output = Assert.Single(page.Images).Pixels.ToArray();
            for (int i = 0; i < samples.Length; i++)
            {
                Assert.Equal(samples[i], output[i * 4]);
            }
        }

        private static byte[] LzwLiterals(byte[] input, int earlyChange)
        {
            List<byte> bytes = [];
            int bits = 0, accumulator = 0, width = 9;
            Put(256);
            for (int i = 0; i < input.Length; i++)
            {
                Put(input[i]);
                if (i == 254 - earlyChange) { width = 10; }
            }
            Put(257);
            if (bits > 0) { bytes.Add((byte)(accumulator << (8 - bits))); }
            return bytes.ToArray();

            void Put(int code)
            {
                accumulator = (accumulator << width) | code;
                bits += width;
                while (bits >= 8)
                {
                    bits -= 8;
                    bytes.Add((byte)(accumulator >> bits));
                }
                accumulator &= (1 << bits) - 1;
            }
        }

        private static byte[] Zlib(byte[] input)
        {
            using MemoryStream output = new();
            using (ZLibStream zlib = new(output, CompressionLevel.NoCompression, leaveOpen: true)) { zlib.Write(input); }
            return output.ToArray();
        }
    }
}
