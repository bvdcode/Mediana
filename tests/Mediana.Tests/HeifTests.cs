// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Images.Heif;
using Mediana.Images.Heif.Container;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using System.Runtime.InteropServices;
using Mediana.Images.Heif.Hevc;
using Mediana.Codecs.Hevc;

namespace Mediana.Tests
{
    public class HeifTests
    {
        private static string Root => Path.Combine(AppContext.BaseDirectory, "Data", "Heif");

        [Fact]
        public async Task MetadataRetainsNativeDeclarationsAndOwnedExifWithoutDecodingSamples() =>
            await HeifExifTestInput.VerifyAsync(Root);

        [Fact]
        public async Task ParallelWavefrontSamplesAndCancellationAreCorrect()
        {
            await HeifReferenceTestInput.VerifyWavefrontAsync();
            HevcSliceHeader slice = await IntraPictureFixture.ReadSliceAsync("wpp-8bit.hevc");
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await new IntraPictureDecoder(slice).DecodeAsync(4, new CancellationToken(true)).WaitAsync(TimeSpan.FromSeconds(10)));
        }

        [Fact]
        public async Task AllFortyTwoIndependentRgbaReferencesMatch()
        {
            await HeifReferenceTestInput.VerifyAllAsync(Root);
        }

        [Fact]
        public async Task RegisteredFramesRemainIndependentAfterInputAndWorkspaceReuse() =>
            await HeifFrameOwnershipTestInput.VerifyAsync(Root);

        [Theory]
        [InlineData(ChromaUpsamplingFilter.NearestNeighbor)]
        [InlineData(ChromaUpsamplingFilter.Bilinear)]
        [InlineData(ChromaUpsamplingFilter.Bicubic)]
        [InlineData(ChromaUpsamplingFilter.Lanczos3)]
        public Task IccProfilesSurviveCopiedAndDirectFramesAndUseCommonConversion(ChromaUpsamplingFilter filter) =>
            HeifFrameOwnershipTestInput.VerifyIccAsync(Root, Path.Combine(AppContext.BaseDirectory, "Data", "Icc"), filter);

        [Fact]
        public Task AllFiltersPreserveVisibleGeometryAndAlpha() => HeifReferenceTestInput.VerifyFiltersAsync(Root);

        [Fact]
        public async Task OutputBudgetIsReservedBeforePictureDecodingAndReleasedOnFailure()
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(Root, "basic-8bit.heic"));
            HeifContainer container = new HeifContainerReader(HeicDecodeOptions.Default).Read(data);
            ReadOnlyMemory<byte> coded = container.ReadData(container.PrimaryItemId);
            Assert.True(MemoryMarshal.TryGetArray(coded, out ArraySegment<byte> segment));
            Assert.Same(data, segment.Array);
            data.AsSpan(segment.Offset, segment.Count).Clear();
            HeicImageDecoder decoder = new(SampleAspectRatio.Square);
            MediaBufferAllocator insufficient = new(4);
            await Assert.ThrowsAsync<MediaMemoryLimitException>(async () => await decoder.DecodeAsync(data, new(), insufficient));
            MediaBufferAllocator output = new(64 * 48 * 4);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await decoder.DecodeAsync(data, new(), output));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await decoder.DecodeAsync(data, new(), output, new(true)));
            Assert.Equal(0, insufficient.AllocatedBytes);
            Assert.Equal(0, output.AllocatedBytes);
            byte[] profiled = await File.ReadAllBytesAsync(Path.Combine(Root, "basic-8bit.heic"));
            int nclx = profiled.AsSpan().IndexOf("nclx"u8);
            Assert.True(nclx >= 0);
            "prof"u8.CopyTo(profiled.AsSpan(nclx, 4));
            using (VideoFrame frame = await decoder.DecodeAsync(profiled, new(), output))
            {
                Assert.IsType<IccColorDescription>(frame.Format.ColorDescription);
                Assert.Throws<InvalidDataException>(() => Processing.SrgbConverter.Apply(frame, output));
            }
            Assert.Equal(0, output.AllocatedBytes);
        }

        [Fact]
        public async Task EmptyIccPropertyIsIgnoredWhenNclxIsPresent()
        {
            string path = "/storage/heic-samples/ente/IMG_8606_rotate_90_cw_contains_text.HEIC";
            if (!File.Exists(path))
            {
                return;
            }

            using FileStream input = File.OpenRead(path);
            MediaInfo info = await MediaFile.ProbeAsync(input);
            Assert.NotNull(info.Image);
            Assert.DoesNotContain(info.Image.Metadata.Properties, property => property.Namespace == "icc");
            Assert.Equal(0, input.Position);
            using MemoryStream output = new();
            VisualExportResult result = await MediaFile.ExtractFrameAsync(input, output, options: new()
            {
                MaximumWidth = 64,
                MaximumHeight = 64,
                BufferBudgetBytes = 512L * 1024 * 1024
            });
            Assert.InRange(result.Width, 1, 64);
            Assert.InRange(result.Height, 1, 64);
            Assert.Equal(0, input.Position);
        }

        [Fact]
        public async Task RealHeicCorpusOpensThroughMediaFileAndPreservesDisplayGeometry()
        {
            string root = "/storage/heic-samples";
            if (!Directory.Exists(root))
            {
                return;
            }

            string[] paths = [
                "ente/1718_rotate_90_cw.HEIC", "ente/7765_horizontal_normal.HEIC",
                "ente/7949_mirror_horizontal_rotate_270_cw.HEIC", "ente/IMG_8606_rotate_90_cw_contains_text.HEIC",
                "ente/IMG_0682_pano.HEIC", "libheif/rainbow-451x461.heic", "libheif/clap_cropped.heic",
                "libheif/with-alpha-512x512.heic", "heic-fyi/valid/alpha-transparency.heic",
                "heic-fyi/valid/basic-8bit-srgb.heic", "heic-fyi/valid/chroma-420.heic",
                "heic-fyi/valid/chroma-444.heic", "heic-fyi/valid/depth-map.heic",
                "heic-fyi/valid/display-p3-10bit.heic", "heic-fyi/valid/exif-gps-date.heic",
                "heic-fyi/valid/generic-mif1-brand.heif", "heic-fyi/valid/greyscale-monochrome.heic",
                "heic-fyi/valid/grid-12mp-512px-tiles.heic", "heic-fyi/valid/hdr-pq-10bit-bt2020.heic",
                "heic-fyi/valid/large-48mp-grid.heic",
                "heic-fyi/valid/multi-image-burst.heic", "heic-fyi/valid/orientation-1.heic",
                "heic-fyi/valid/orientation-2.heic", "heic-fyi/valid/orientation-3.heic",
                "heic-fyi/valid/orientation-4.heic", "heic-fyi/valid/orientation-5.heic",
                "heic-fyi/valid/orientation-6.heic", "heic-fyi/valid/orientation-7.heic",
                "heic-fyi/valid/orientation-8.heic", "heic-fyi/valid/thumbnail-embedded.heic"
            ];
            long standardBudget = 256L * 1024 * 1024;
            long largeBudget = 512L * 1024 * 1024;
            int processed = 0;
            foreach (string relativePath in paths)
            {
                string path = Path.Combine(root, relativePath);
                if (!File.Exists(path))
                {
                    continue;
                }

                long budget = relativePath.EndsWith("IMG_0682_pano.HEIC", StringComparison.Ordinal)
                    || relativePath.EndsWith("large-48mp-grid.heic", StringComparison.Ordinal)
                    ? largeBudget : standardBudget;
                using FileStream input = File.OpenRead(path);
                MediaInfo info = await MediaFile.ProbeAsync(input, new MediaOpenOptions { BufferBudgetBytes = budget });
                Assert.NotNull(info.Image);
                Assert.True(info.Image.Width > 0);
                Assert.True(info.Image.Height > 0);
                using MemoryStream output = new();
                VisualExportResult result = await MediaFile.ExtractFrameAsync(input, output, options: new()
                {
                    MaximumWidth = 256,
                    MaximumHeight = 256,
                    BufferBudgetBytes = budget
                });
                Assert.InRange(result.Width, 1, 256);
                Assert.InRange(result.Height, 1, 256);
                Assert.InRange(Math.Abs((long)result.Width * info.Image.Height - (long)result.Height * info.Image.Width),
                    0, Math.Max(info.Image.Width, info.Image.Height));
                Assert.Equal(0, input.Position);
                processed++;
            }
            Assert.Equal(paths.Length, processed);
        }

        [Fact]
        public async Task DamagedHeicCorpusRemainsRejected()
        {
            string root = "/storage/heic-samples/heic-fyi/negative";
            if (!Directory.Exists(root))
            {
                return;
            }

            foreach (string name in new[] { "broken-truncated.heic", "broken-ftyp.heic" })
            {
                using FileStream input = File.OpenRead(Path.Combine(root, name));
                await Assert.ThrowsAnyAsync<Exception>(() => MediaFile.ExtractFrameAsync(input, Stream.Null));
            }
        }

        [Fact]
        public async Task OwnsInputAndIndependentConcurrentOutput()
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(Root, "grid-alpha.heic"));
            HeicDocument document = HeicDocument.Load(data);
            data.AsSpan().Clear();
            RgbaImage[] images = await Task.WhenAll(document.DecodePrimaryAsync(), document.DecodePrimaryAsync());
            Assert.Equal(images[0].Pixels.ToArray(), images[1].Pixels.ToArray());
            Assert.False(images[0].Pixels.Equals(images[1].Pixels));
            RgbaImage selected = await document.DecodeImageAsync(document.PrimaryItemId);
            Assert.Equal(images[0].Pixels.ToArray(), selected.Pixels.ToArray());
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => document.DecodeImageAsync(uint.MaxValue));
        }

        [Fact]
        public async Task InputPixelItemLimitsAndMalformedInputAreRejected()
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(Root, "grid.heic"));
            Assert.Throws<InvalidDataException>(() => HeicDocument.Load(data, new(maxInputBytes: data.Length - 1)));
            Assert.Throws<InvalidDataException>(() => HeicDocument.Load(data, new(maxPixels: 1)));
            Assert.Throws<InvalidDataException>(() => HeicDocument.Load(data, new(maxItems: 1)));
            foreach (int length in new[] { 0, 1, 8, 16, data.Length / 2, data.Length - 1 })
            {
                Assert.Throws<InvalidDataException>(() => HeicDocument.Load(data.AsMemory(0, length)));
            }
        }

        [Fact]
        public async Task LoadingPreservesStreamOwnershipAndObservesCancellation()
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(Root, "basic-8bit.heic"));
            using MemoryStream stream = new(data);
            HeicDocument document = await HeicDocument.LoadAsync(stream);
            Assert.True(stream.CanRead);
            RgbaImage image = await document.DecodePrimaryAsync();
            Assert.Equal(64, image.Width);
            Assert.Equal(48, image.Height);
            stream.Position = 0;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HeicDocument.LoadAsync(stream, cancellationToken: new CancellationToken(true)));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => document.DecodePrimaryAsync(new CancellationToken(true)));
        }
    }
}
