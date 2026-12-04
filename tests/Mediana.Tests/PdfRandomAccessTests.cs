// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Text;
using Mediana.Documents;
using Mediana.Documents.Pdf;
using Mediana.Drawing;
using Xunit;

namespace Mediana.Tests
{
    public class PdfRandomAccessTests
    {
        [Fact]
        public async Task FirstPageAndEarlyTextSkipLatePagesAndUnusedResources()
        {
            byte[] input = CreateDocument();
            int image = input.AsSpan().IndexOf("9 0 obj"u8);
            int end = input.AsSpan().IndexOf("10 0 obj"u8);
            PdfReaderOptions reader = new() { Text = new() { SubstituteMissingFonts = true } };
            PdfRenderOptions preview = new() { Dpi = 72, Supersampling = 1 };
            using PdfDocument memory = PdfReader.Open(input, reader);
            using PixelBuffer expected = await PdfRenderer.RenderPageAsync(memory, 1, preview);

            await using TrackingRandomAccessSource renderSource = new(input, 137);
            using (PdfDocument document = await PdfReader.OpenAsync(renderSource, reader))
            {
                Assert.Equal(3, document.PageCount);
                using PixelBuffer actual = await PdfRenderer.RenderPageAsync(document, 1, preview);
                Assert.Equal(expected.Pixels.ToArray(), actual.Pixels.ToArray());
            }
            Assert.False(renderSource.IsDisposed);
            Assert.DoesNotContain(renderSource.Reads, range => range.Offset < end - 1024 && range.Offset + range.Length > image + 1024);
            Assert.InRange(renderSource.Reads.Sum(range => range.Length), 1, 16 * 1024);

            await using TrackingRandomAccessSource textSource = new(input, 53);
            using PdfDocument text = await PdfReader.OpenAsync(textSource);
            await using IAsyncEnumerator<DocumentTextBlock> blocks = text.ReadTextAsync().GetAsyncEnumerator();
            Assert.True(await blocks.MoveNextAsync());
            Assert.Equal("First page", blocks.Current.Text);
            Assert.DoesNotContain(textSource.Reads, range => range.Offset < end - 1024 && range.Offset + range.Length > image + 1024);
            Assert.InRange(textSource.Reads.Sum(range => range.Length), 1, 16 * 1024);
        }

        [Fact]
        public async Task PendingReadCanBeCancelledAndRetried()
        {
            await using BlockingRandomAccessSource source = new(CreateDocument());
            using PdfDocument document = await PdfReader.OpenAsync(source);
            using CancellationTokenSource cancellation = new();
            source.BlockReads = true;
            Task<PixelBuffer> pending = PdfRenderer.RenderPageAsync(document, 1, cancellationToken: cancellation.Token).AsTask();
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
            source.BlockReads = false;
            PdfPageInfo info = await document.LoadPageInfoAsync(1);
            Assert.Equal(200, info.Width);
        }

        [Fact]
        public async Task RangeSourceHonorsDecodedAndImageBudgets()
        {
            byte[] input = CreateDocument();
            await using TrackingRandomAccessSource decodedSource = new(input);
            using PdfDocument decoded = await PdfReader.OpenAsync(decodedSource, new() { MaximumDecodedBytes = 8 });
            await Assert.ThrowsAsync<InvalidDataException>(() => decoded.LoadPageAsync(1).AsTask());

            await using TrackingRandomAccessSource imageSource = new(input);
            using PdfDocument image = await PdfReader.OpenAsync(imageSource, new() { MaximumImagePixels = 4096 });
            await Assert.ThrowsAsync<InvalidDataException>(() => image.LoadPageAsync(2).AsTask());
            Assert.InRange(imageSource.Reads.Sum(range => range.Length), 1, 16 * 1024);
        }

        [Theory]
        [InlineData(false, "😀fi", DocumentTextStructure.Reconstructed)]
        [InlineData(true, "Привет 😀", DocumentTextStructure.Declared)]
        public async Task SelectedTextKeepsUnicodeAndDeclaredStructure(bool tagged, string expected, DocumentTextStructure structure)
        {
            byte[] input = PdfTextTestData.Create(tagged, unicode: !tagged, actualText: tagged, badSecond: true);
            await using TrackingRandomAccessSource source = new(input, 37);
            using PdfDocument document = await PdfReader.OpenAsync(source);
            List<DocumentTextBlock> blocks = [];
            await foreach (DocumentTextBlock block in document.ReadTextAsync(new() { PartCount = 1 })) { blocks.Add(block); }
            DocumentTextBlock selected = Assert.Single(blocks);
            Assert.Equal(expected, selected.Text);
            Assert.Equal(structure, selected.Structure);
            Assert.Equal(0, selected.PartIndex);
        }

        [Fact]
        public async Task ReadsReferencedObjectsFromCrossReferenceAndObjectStreams()
        {
            using MemoryStream file = new();
            file.Write("%PDF-1.7\n"u8);
            int contents = (int)file.Position;
            file.Write("4 0 obj\n"u8);
            file.Write(PdfTestDocument.Stream("0 0 1 rg 0 0 20 20 re f"u8.ToArray()));
            file.Write("\nendobj\n"u8);
            int container = (int)file.Position;
            string catalog = "<< /Type /Catalog /Pages 2 0 R >>\n";
            string tree = "<< /Type /Pages /Count 1 /Kids [3 0 R] >>\n";
            string page = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Contents 4 0 R >>\n";
            string header = FormattableString.Invariant($"1 0 2 {catalog.Length} 3 {catalog.Length + tree.Length}\n");
            file.Write("5 0 obj\n"u8);
            file.Write(PdfTestDocument.Stream(Encoding.ASCII.GetBytes(header + catalog + tree + page),
                FormattableString.Invariant($"/Type /ObjStm /N 3 /First {header.Length}")));
            file.Write("\nendobj\n"u8);
            int xref = (int)file.Position;
            byte[] entries = new byte[7 * 7];
            Entry(0, 0, 0, 65535);
            for (int number = 1; number <= 3; number++) { Entry(number, 2, 5, (ushort)(number - 1)); }
            Entry(4, 1, contents, 0);
            Entry(5, 1, container, 0);
            Entry(6, 1, xref, 0);
            file.Write("6 0 obj\n"u8);
            file.Write(PdfTestDocument.Stream(entries, "/Type /XRef /Size 7 /Root 1 0 R /W [1 4 2]"));
            file.Write(Encoding.ASCII.GetBytes(FormattableString.Invariant($"\nendobj\nstartxref\n{xref}\n%%EOF\n")));

            await using TrackingRandomAccessSource source = new(file.ToArray(), 29);
            using PdfDocument document = await PdfReader.OpenAsync(source);
            using PixelBuffer pixels = await PdfRenderer.RenderPageAsync(document, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(0, 0, 255), pixels[10, 90]);

            void Entry(int number, byte kind, int offset, ushort generation)
            {
                Span<byte> field = entries.AsSpan(number * 7, 7);
                field[0] = kind;
                BinaryPrimitives.WriteInt32BigEndian(field[1..], offset);
                BinaryPrimitives.WriteUInt16BigEndian(field[5..], generation);
            }
        }

        [Fact]
        public async Task ResolvesWidgetFieldWithoutReadingItsOtherChildren()
        {
            byte[] input = PdfTestDocument.Create("1 0 0 rg 0 0 20 20 re f", pageEntries: "/Annots [5 0 R]", extraObjects:
            [
                PdfTestDocument.Bytes("<< /Type /Annot /Subtype /Widget /Rect [0 0 10 10] /Parent 6 0 R >>"),
                PdfTestDocument.Bytes("<< /FT /Tx /V 7 0 R /Kids [5 0 R 99 0 R] >>"),
                PdfTestDocument.Bytes("()")
            ]);
            await using TrackingRandomAccessSource source = new(input);
            using PdfDocument document = await PdfReader.OpenAsync(source);
            using PixelBuffer image = await PdfRenderer.RenderPageAsync(document, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(255, 0, 0), image[10, 90]);
        }

        private static byte[] CreateDocument() => PdfTestDocument.Write(
            [
                PdfTestDocument.Bytes("<< /Type /Catalog /Pages 2 0 R >>"),
                PdfTestDocument.Bytes("<< /Type /Pages /Count 3 /Kids [3 0 R 6 0 R 7 0 R] /MediaBox [0 0 200 100] /Resources 10 0 R >>"),
                PdfTestDocument.Bytes("<< /Type /Page /Parent 2 0 R /Contents 4 0 R >>"),
                PdfTestDocument.Stream(PdfTestDocument.Bytes("1 0 0 rg 0 0 20 20 re f BT /F 12 Tf 1 0 0 1 40 50 Tm (First page) Tj ET")),
                PdfTestDocument.Bytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
                PdfTestDocument.Bytes("<< /Type /Page /Parent 2 0 R /Contents 8 0 R >>"),
                PdfTestDocument.Bytes("<< /Type /Page /Parent 2 0 R /Contents 8 0 R >>"),
                PdfTestDocument.Stream(PdfTestDocument.Bytes("q 200 0 0 100 0 0 cm /Late Do Q")),
                PdfTestDocument.Stream(new byte[3 * 1024 * 1024], "/Type /XObject /Subtype /Image /Width 1024 /Height 1024 /BitsPerComponent 8 /ColorSpace /DeviceRGB"),
                PdfTestDocument.Bytes("<< /Font << /F 5 0 R >> /XObject << /Late 9 0 R >> >>")
            ]);
    }
}
