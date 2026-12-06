// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Jpeg;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Images.Insta360;

namespace Mediana.Codecs.Raster.Tests
{
    public class Insta360JpegImageDecoderTests
    {
        [Fact]
        public async Task PrimaryPictureAndItsMetadataSurviveASecondJpegAndTheCameraTrailer()
        {
            byte[] primary = await ReadFixtureAsync("metadata-preview.jpg");
            byte[] secondary = await ReadFixtureAsync("cmyk-plain.jpg");
            byte[] cameraImage = CameraImage(primary, secondary);
            JpegImageDecoder jpeg = new();
            Insta360JpegImageDecoder decoder = new(jpeg);
            Assert.True(decoder.CanDecode(cameraImage.AsSpan(0, decoder.ProbeLength), cameraImage.Length));
            Assert.Equal(jpeg.ImplementationId, decoder.ImplementationId);

            ImageInfo original = await jpeg.ReadInfoAsync(primary);
            ImageInfo inspected = await decoder.ReadInfoAsync(cameraImage);
            Assert.Equal("insp", inspected.FormatId);
            Assert.Equal((original.Width, original.Height), (inspected.Width, inspected.Height));
            Assert.Equal(original.Metadata.Scope, inspected.Metadata.Scope);
            Assert.Equal(original.Metadata.Properties.Select(property => (property.Namespace, property.Name)),
                inspected.Metadata.Properties.Select(property => (property.Namespace, property.Name)));

            MediaBufferAllocator allocator = new(256 * 1024);
            using (VideoFrame expected = await jpeg.DecodeAsync(primary, new(), allocator))
            using (VideoFrame actual = await decoder.DecodeAsync(cameraImage, new(), allocator))
            {
                Assert.Equal((expected.Format.Width, expected.Format.Height, expected.Format.PixelFormat),
                    (actual.Format.Width, actual.Format.Height, actual.Format.PixelFormat));
                Assert.True(expected.Data.Span.SequenceEqual(actual.Data.Span));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task OrdinaryJpegRetainsItsIdentityAndRejectsAnUnknownTail()
        {
            byte[] jpeg = await ReadFixtureAsync("metadata-preview.jpg");
            Insta360JpegImageDecoder decoder = new(new());
            Assert.Equal("jpeg", (await decoder.ReadInfoAsync(jpeg)).FormatId);
            byte[] withUnrecognizedTail = [.. jpeg, 13, 42];
            await Assert.ThrowsAsync<InvalidDataException>(() => decoder.ReadInfoAsync(withUnrecognizedTail).AsTask());
            await Assert.ThrowsAsync<InvalidDataException>(() => decoder.DecodeAsync(withUnrecognizedTail, new(), new(256 * 1024)).AsTask());
        }

        [Fact]
        public async Task ARecognizedTrailerCannotShortenThePrimaryJpegOrReferenceBytesOutsideTheFile()
        {
            byte[] jpeg = await ReadFixtureAsync("metadata-preview.jpg");
            Insta360JpegImageDecoder decoder = new(new());
            byte[] tooShort = CameraImage(jpeg.AsSpan(0, jpeg.Length - 2), []);
            await Assert.ThrowsAsync<InvalidDataException>(() => decoder.ReadInfoAsync(tooShort).AsTask());
            byte[] invalidLength = CameraImage(jpeg, []);
            BinaryPrimitives.WriteUInt32LittleEndian(invalidLength.AsSpan(invalidLength.Length - 40), uint.MaxValue);
            await Assert.ThrowsAsync<InvalidDataException>(() => decoder.ReadInfoAsync(invalidLength).AsTask());
            await Assert.ThrowsAsync<OperationCanceledException>(() => decoder.ReadInfoAsync(jpeg, new(true)).AsTask());
        }

        private static Task<byte[]> ReadFixtureAsync(string name) => File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", name));

        private static byte[] CameraImage(ReadOnlySpan<byte> primary, ReadOnlySpan<byte> alternate)
        {
            byte[] data = new byte[primary.Length + alternate.Length + 78];
            primary.CopyTo(data);
            alternate.CopyTo(data.AsSpan(primary.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(data.Length - 40), 78);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(data.Length - 36), 3);
            "8db42d694ccc418790edff439fe026bf"u8.CopyTo(data.AsSpan(data.Length - 32));
            return data;
        }
    }
}
