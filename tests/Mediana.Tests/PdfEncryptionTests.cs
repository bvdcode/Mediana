// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Pdf;
using Mediana.Drawing;

namespace Mediana.Tests
{
    public class PdfEncryptionTests
    {
        [Theory]
        [InlineData(1, 2, 40, "c92422687facee686e373f10b5c7d04738053152f7e2ee30e11c69ec442576ab",
            "174357b502115652c3267ef0401132eed0971593dfb4d2f7a86b4505cb27ed70", "790bbe24be7b4748273ccd8829b7fe5472a60bb1bb71a8cf88")]
        [InlineData(2, 3, 128, "566fa873ee33c797cd3b904fdadf814afa34df9a38f6ed41b984e2c6da2aa6f5",
            "8357711a94d55a8f3162e82e3392eb6f28bf4e5e4e758a4164004e56fffa0108", "6b287c4c6140606e7822aa45e0a3380b99b367fae3072ab5c1")]
        public void StandardRc4AcceptsAnEmptyUserPassword(int version, int revision, int length, string owner, string user, string contents)
        {
            using PdfDocument document = PdfReader.Open(Create(version, revision, length, owner, user, contents));
            using PixelBuffer page = PdfRenderer.Render(document, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(0, 0, 255), page[100, 50]);
        }

        [Fact]
        public void StandardRc4ReportsWhenTheUserPasswordIsRequired()
        {
            byte[] input = Create(2, 3, 128, "0cb59758c93428b2818490476b500a03b01a917a1764d2c9b8a64b8e6e11f10f",
                "e49691fddaf035fc7b648d5490188e4a28bf4e5e4e758a4164004e56fffa0108", "608e5a9db0bcf0752d33b5cd3cbcdcb9f8d8eb1a6e2a8f7201");
            Assert.Equal("The PDF requires a password.", Assert.Throws<NotSupportedException>(() => PdfReader.Open(input)).Message);
        }

        [Theory]
        [InlineData("aes128")]
        [InlineData("aes256-r5")]
        [InlineData("aes256-r6")]
        public async Task StandardAesReadsAnEncryptedAndCompressedStreamWithAnEmptyPassword(string name)
        {
            byte[] input = await File.ReadAllBytesAsync(SecuritySample(name));
            using PdfDocument document = PdfReader.Open(input);
            using PixelBuffer page = PdfRenderer.Render(document, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(0, 0, 255), page[100, 50]);
        }

        [Fact]
        public async Task Aes256ReportsWhenThePasswordIsRequired()
        {
            byte[] input = await File.ReadAllBytesAsync(SecuritySample("aes256-locked"));
            Assert.Equal("The PDF requires a password.", Assert.Throws<NotSupportedException>(() => PdfReader.Open(input)).Message);
        }

        private static string SecuritySample(string name) => Path.Combine(AppContext.BaseDirectory, "Data", "PdfSecurity", name + ".pdf");

        private static byte[] Create(int version, int revision, int length, string owner, string user, string contents)
        {
            const string identifier = "3762356234653231373933626339336132323065633634323864366439636563";
            return PdfTestDocument.Write(
            [
                PdfTestDocument.Bytes("<< /Type /Catalog /Pages 2 0 R >>"),
                PdfTestDocument.Bytes("<< /Type /Pages /Count 1 /Kids [3 0 R] >>"),
                PdfTestDocument.Bytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Resources << >> /Contents 5 0 R >>"),
                PdfTestDocument.Bytes(FormattableString.Invariant($"<< /Filter /Standard /V {version} /R {revision} /Length {length} /P -4 /O <{owner}> /U <{user}> >>")),
                PdfTestDocument.Stream(Convert.FromHexString(contents))
            ], $"/Encrypt 4 0 R /ID [<{identifier}> <{identifier}>]");
        }
    }
}
