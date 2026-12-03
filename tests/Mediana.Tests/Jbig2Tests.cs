// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Jbig2;
using Mediana.Codecs.Png;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Processing;
using static Mediana.Tests.Jbig2TestInput;

namespace Mediana.Tests
{
    public class Jbig2Tests
    {
        private static string Root => Path.Combine(AppContext.BaseDirectory, "Data", "Jbig2");

        [Fact]
        public async Task AllNinetyEightIndependentReferencesMatch()
        {
            await Jbig2ReferenceTestInput.VerifyAllAsync(Root);
        }

        [Theory]
        [InlineData(int.MaxValue, 1)]
        [InlineData(7, 8)]
        public async Task ExportUsesPackedPngWhenPresentationPreservesThePage(int maximumWidth, byte pngBitDepth)
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Root, "mmr-odd.jb2"));
            Jbig2ImageDecoder decoder = new(new SampleAspectRatio(4, 3));
            MediaEngine engine = new MediaEngineBuilder().AddImageDecoder(decoder).Build();
            MediaBufferAllocator allocator = new(128 * 1024);
            await using TrackingRandomAccessSource source = new(input);
            using MemoryStream output = new();
            int colorPolicyCalls = 0;
            await engine.ExportPreviewAsync(source, output, new PngImageEncoder(), allocator, new()
            {
                MaximumWidth = maximumWidth,
                ColorResolver = format =>
                {
                    colorPolicyCalls++;
                    return format.GetColorInterpretation();
                }
            });
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Equal(1, colorPolicyCalls);
            byte[] encoded = output.ToArray();
            Assert.Equal(pngBitDepth, encoded[24]);

            using VideoFrame rgba = await decoder.DecodeAsync(input, new(), allocator);
            Assert.Equal(VideoPixelFormat.Rgba32, rgba.Format.PixelFormat);
            using VideoFrame expected = maximumWidth < rgba.Format.Width
                ? SrgbPreview.Fit(rgba, VideoDisplayMatrix.Identity, maximumWidth, int.MaxValue, allocator)
                : rgba.Retain();
            using VideoFrame decoded = await new PngImageDecoder().DecodeAsync(encoded, new(), allocator);
            Assert.Equal(expected.Format.SampleAspectRatio, decoded.Format.SampleAspectRatio);
            Assert.Equal(expected.Format.Width, decoded.Format.Width);
            Assert.Equal(expected.Format.Height, decoded.Format.Height);
            Assert.Equal(expected.Data.ToArray(), decoded.Data.ToArray());
        }

        [Fact]
        public async Task ResourceLimitsAndCancellationAreEnforced()
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(Root, "text-h0-mmr0-t0-c1-x0.jb2"));
            Jbig2DecodeOptions[] options =
            [
                new() { MaximumEncodedBytes = data.Length - 1 },
                new() { MaximumPixels = 100 },
                new() { MaximumWorkingBytes = 1024 },
                new() { MaximumDecodedPixels = 10 },
                new() { MaximumSegments = 2 },
                new() { MaximumSymbols = 2 },
                new() { MaximumInstances = 2 },
                new() { ExpectedWidth = 1 },
                new() { ExpectedHeight = 1 }
            ];
            foreach (Jbig2DecodeOptions option in options)
            {
                Assert.Throws<InvalidDataException>(() => Jbig2Decoder.Decode(data, options: option));
            }
            Assert.Throws<OperationCanceledException>(() => Jbig2Decoder.Decode(data, cancellationToken: new CancellationToken(true)));
            Assert.Throws<ArgumentOutOfRangeException>(() => Jbig2Decoder.Decode(data, options: new() { MaximumPages = 0 }));
        }

        [Theory]
        [InlineData("generic-t0-tp0-at0")]
        [InlineData("mmr-noise")]
        [InlineData("text-refined-h1-t0")]
        [InlineData("custom-huffman")]
        public async Task TruncatedSegmentsAreRejected(string name)
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(Root, name + ".jb2"));
            foreach (int length in new[] { 0, 1, 8, 9, 10, 20, data.Length / 2, data.Length - 1 })
            {
                Assert.Throws<InvalidDataException>(() => Jbig2Decoder.Decode(data.AsMemory(0, length)));
            }
        }

        [Fact]
        public async Task MultiplePageAssociationsAndPackedPixelsArePreserved()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Root, "mmr-odd.jb2"));
            byte[] expected = await File.ReadAllBytesAsync(Path.Combine(Root, "mmr-odd.bin"));
            List<byte[]> parts = Parts(input);
            byte[] data = [.. Segment(1, 48, 1, parts[0]), .. Segment(2, 38, 1, parts[1]),
                .. Segment(3, 48, 300, parts[0]), .. Segment(4, 38, 300, parts[1])];
            Jbig2Document result = Jbig2Decoder.Decode(data);
            Assert.Equal(new uint[] { 1, 300 }, result.Pages.Select(page => page.Number));
            foreach (Jbig2Page page in result.Pages)
            {
                Assert.Equal(expected, page.Data.ToArray());
                for (int y = 0; y < page.Height; y++)
                {
                    for (int x = 0; x < page.Width; x++)
                    {
                        Assert.Equal((expected[y * page.Stride + x / 8] & (128 >> (x % 8))) != 0, page.GetPixel(x, y));
                    }
                }
            }
            Assert.Throws<InvalidDataException>(() => Jbig2Decoder.Decode(data, options: new() { MaximumPages = 1 }));
        }

        [Theory]
        [InlineData("mmr-one", true, false)]
        [InlineData("mmr-one", true, true)]
        [InlineData("generic-t3-tp1-at1", false, false)]
        [InlineData("generic-t3-tp1-at1", false, true)]
        public async Task UnknownLengthImmediateRegionEndsAtItsRowCount(string name, bool mmr, bool randomAccess)
        {
            byte[] source = await File.ReadAllBytesAsync(Path.Combine(Root, name + ".jb2"));
            List<byte[]> parts = Parts(source);
            uint rows = BinaryPrimitives.ReadUInt32BigEndian(parts[1].AsSpan(4));
            byte[] unknown = Segment(2, 38, 1, [.. parts[1], .. (mmr ? new byte[2] : []), 0, 0, 0, 0]);
            BinaryPrimitives.WriteUInt32BigEndian(unknown.AsSpan(10), uint.MaxValue);
            BinaryPrimitives.WriteUInt32BigEndian(unknown.AsSpan(18), 200_000_000);
            BinaryPrimitives.WriteUInt32BigEndian(unknown.AsSpan(unknown.Length - 4), rows);
            byte[] page = Segment(1, 48, 1, parts[0]);
            byte[] endPage = Segment(3, 49, 1, []), endFile = Segment(4, 51, 0, []);
            byte[] input = randomAccess
                ? [.. source.AsSpan(0, 8), 2, .. page.AsSpan(0, 14), .. unknown.AsSpan(0, 14), .. endPage, .. endFile, .. page.AsSpan(14), .. unknown.AsSpan(14)]
                : [.. page, .. unknown, .. endPage, .. endFile];
            Jbig2Page bitmap = Assert.Single(Jbig2Decoder.Decode(input).Pages);
            byte[] expected = await File.ReadAllBytesAsync(Path.Combine(Root, name + ".bin"));
            Assert.Equal(expected, bitmap.Data.ToArray());

            BinaryPrimitives.WriteUInt32BigEndian(unknown.AsSpan(18), rows + 2);
            BinaryPrimitives.WriteUInt32BigEndian(unknown.AsSpan(unknown.Length - 4), rows + 3);
            Assert.Throws<InvalidDataException>(() => Jbig2Decoder.Decode((byte[])[.. page, .. unknown]));
            Assert.Throws<InvalidDataException>(() => Jbig2Decoder.Decode((byte[])[.. page, .. unknown.AsSpan(0, unknown.Length - 1)]));
        }

        [Fact]
        public async Task InvalidSegmentReferencesAreRejected()
        {
            List<byte[]> parts = Parts(await File.ReadAllBytesAsync(Path.Combine(Root, "mmr-odd.jb2")));
            byte[] page = Segment(1, 48, 1, parts[0]);
            Assert.Throws<InvalidDataException>(() => Jbig2Decoder.Decode((byte[])[.. page, .. page]));
            Assert.Throws<InvalidDataException>(() => Jbig2Decoder.Decode(Segment(1, 38, 1, parts[1])));
            Assert.Throws<InvalidDataException>(() => Jbig2Decoder.Decode((byte[])[.. page, .. Segment(3, 38, 1, parts[1], 2)]));
            Assert.Throws<InvalidDataException>(() => Jbig2Decoder.Decode((byte[])[.. page, .. Segment(3, 38, 1, parts[1], 4)]));
            Assert.Throws<NotSupportedException>(() => Jbig2Decoder.Decode((byte[])[.. page, .. Segment(2, 62, 0, [128, 0, 0, 0])]));
        }

    }
}
