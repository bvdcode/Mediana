// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Text;
using Mediana.Documents.Pdf;
using Mediana.Drawing;
using Xunit;
namespace Mediana.Tests
{
    public class PdfStructureTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task NewestCrossReferenceEntryWinsAcrossIncrementalUpdates(bool freed)
        {
            byte[] initial = PdfTestDocument.Create("1 0 0 rg 10 10 20 20 re f");
            string text = Encoding.Latin1.GetString(initial);
            string previous = text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 9)..].Trim().Split('\n')[0];
            using MemoryStream output = new(); output.Write(initial);
            long replacement = output.Position;
            output.Write(PdfTestDocument.Bytes("4 0 obj\n")); output.Write(PdfTestDocument.Stream(PdfTestDocument.Bytes("0 0 1 rg 10 10 20 20 re f"))); output.Write(PdfTestDocument.Bytes("\nendobj\n"));
            long xref = output.Position;
            string entry = freed ? "0000000000 00001 f" : replacement.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n";
            output.Write(PdfTestDocument.Bytes($"xref\n4 1\n{entry} \ntrailer\n<< /Size 5 /Root 1 0 R /Prev {previous} >>\nstartxref\n{xref}\n%%EOF\n"));
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(output.ToArray()));
            await using TrackingRandomAccessSource source = new(output.ToArray(), 71);
            using PdfDocument streamed = await PdfReader.OpenAsync(source);
            if (freed)
            {
                Assert.Throws<InvalidDataException>(() => document.GetPage(1));
                await Assert.ThrowsAsync<InvalidDataException>(() => streamed.LoadPageAsync(1).AsTask());
            }
            else
            {
                PdfRenderOptions options = new() { Dpi = 72, Supersampling = 1 };
                using PixelBuffer memory = PdfRenderer.Render(document.GetPage(1), options);
                using PixelBuffer range = await PdfRenderer.RenderPageAsync(streamed, 1, options);
                Assert.Equal(new Rgba32(0, 0, 255), memory[15, 85]);
                Assert.Equal(memory.Pixels.ToArray(), range.Pixels.ToArray());
            }
        }
        [Fact]
        public async Task CyclicPageTreesAndExcessiveDecodedStreamsAreRejected()
        {
            byte[] initial = PdfTestDocument.Create("0 0 m 1 1 l S");
            byte[] cycle = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(initial).Replace("/Kids [3 0 R]", "/Kids [2 0 R]", StringComparison.Ordinal));
            await Assert.ThrowsAsync<InvalidDataException>(() => PdfReader.ReadAsync(new MemoryStream(cycle)));
            using PdfDocument document = await PdfReader.ReadAsync(new MemoryStream(initial), new() { MaximumDecodedBytes = 2 });
            Assert.Throws<InvalidDataException>(() => document.GetPage(1));
        }
        [Fact]
        public async Task MissingFontOutlinesAreReportedOnlyForPaintedText()
        {
            byte[] font = PdfTestDocument.Bytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
            byte[] initial = PdfTestDocument.Create("BT /F 12 Tf ET 1 0 0 rg 0 0 10 10 re f", resources: "/Font << /F 5 0 R >>", extraObjects: font);
            using PdfDocument unused = await PdfReader.ReadAsync(new MemoryStream(initial));
            Assert.Empty(unused.GetPage(1).UnsupportedFeatures);
            byte[] text = PdfTestDocument.Create("BT /F 12 Tf (Actual text) Tj ET", resources: "/Font << /F 5 0 R >>", extraObjects: font);
            PdfReaderOptions strictOptions = new() { Text = new() };
            using PdfDocument painted = await PdfReader.ReadAsync(new MemoryStream(text), strictOptions);
            Assert.Throws<NotSupportedException>(() => PdfRenderer.Render(painted.GetPage(1)));
        }
    }
}
