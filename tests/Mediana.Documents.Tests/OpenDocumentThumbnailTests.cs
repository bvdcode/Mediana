// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.IO.Compression;
using System.Text;
using Mediana.Documents.OpenDocument;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class OpenDocumentThumbnailTests
    {
        private const string MimePrefix = "application/vnd.oasis.opendocument.";
        private const string ThumbnailPart = "Thumbnails/thumbnail.png";
        private static readonly byte[] Png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aUioAAAAASUVORK5CYII=");

        [Theory]
        [InlineData("text")]
        [InlineData("spreadsheet")]
        [InlineData("presentation")]
        [InlineData("graphics")]
        public async Task ReturnsOriginalPngWithoutReadingDocumentContent(string kind)
        {
            await using CountingSourceStream source = new(Create(MimePrefix + kind, Png, largePart: true)) { RequireAsyncReads = true };
            byte[]? actual = await OpenDocumentThumbnailReader.ReadAsync(source, maximumThumbnailBytes: Png.Length);
            Assert.Equal(Png, actual);
            Assert.InRange(source.BytesRead, Png.Length, 16 * 1024);
            Assert.False(source.Disposed);
        }

        [Fact]
        public async Task DistinguishesMissingThumbnailFromUnsupportedPackageAndInvalidPreview()
        {
            await using MemoryStream missing = Create(MimePrefix + "graphics", null);
            Assert.Null(await OpenDocumentThumbnailReader.ReadAsync(missing));
            await using MemoryStream unsupported = Create("application/zip", Png);
            await Assert.ThrowsAsync<NotSupportedException>(() => OpenDocumentThumbnailReader.ReadAsync(unsupported).AsTask());
            await using MemoryStream invalid = Create(MimePrefix + "graphics", "not PNG"u8.ToArray());
            await Assert.ThrowsAsync<InvalidDataException>(() => OpenDocumentThumbnailReader.ReadAsync(invalid).AsTask());
        }

        [Fact]
        public async Task EnforcesByteLimitsAndCancelsOutstandingRead()
        {
            await using MemoryStream large = Create(MimePrefix + "text", Png);
            await Assert.ThrowsAsync<InvalidDataException>(() => OpenDocumentThumbnailReader.ReadAsync(large,
                maximumThumbnailBytes: Png.Length - 1).AsTask());
            await Assert.ThrowsAsync<InvalidDataException>(() => OpenDocumentThumbnailReader.ReadAsync(large,
                new() { MaximumInputBytes = large.Length - 1 }).AsTask());

            await using CountingSourceStream source = new(Create(MimePrefix + "text", Png)) { RequireAsyncReads = true, PauseReads = true };
            using CancellationTokenSource cancellation = new();
            Task<byte[]?> pending = OpenDocumentThumbnailReader.ReadAsync(source, cancellationToken: cancellation.Token).AsTask();
            await source.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(source.Disposed);
        }

        private static MemoryStream Create(string mimeType, byte[]? png, bool largePart = false)
        {
            MemoryStream stream = new();
            using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                Write("mimetype", Encoding.ASCII.GetBytes(mimeType));
                if (png is not null) { Write(ThumbnailPart, png); }
                if (largePart) { Write("content.xml", new byte[2 * 1024 * 1024]); }

                void Write(string name, ReadOnlySpan<byte> bytes)
                {
                    using Stream part = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
                    part.Write(bytes);
                }
            }
            stream.Position = 0;
            return stream;
        }
    }
}
