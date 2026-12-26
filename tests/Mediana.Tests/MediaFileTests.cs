// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    public class MediaFileTests
    {
        [Theory]
        [InlineData(MediaFrameFormat.Png)]
        [InlineData(MediaFrameFormat.Jpeg)]
        [InlineData(MediaFrameFormat.Webp)]
        public async Task DetectsStreamAtOffsetAndExportsBoundedFrame(MediaFrameFormat format)
        {
            byte[] bytes = await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4");
            using MemoryStream input = new([1, 2, 3, .. bytes]);
            input.Position = 3;
            MediaInfo info = await MediaFile.ProbeAsync(input);
            Assert.Equal("mp4", info.Container?.FormatId);
            Assert.Equal(2, info.Streams.Count);
            Assert.NotEmpty(info.StreamMetadata);
            Assert.Equal(3, input.Position);

            using MemoryStream image = new();
            VisualExportResult result = await MediaFile.ExtractFrameAsync(input, image, TimeSpan.FromMilliseconds(250),
                new() { MaximumWidth = 32, Format = format });
            Assert.Equal(32, result.Width);
            Assert.Equal(24, result.Height);
            Assert.Equal(3, input.Position);
            Assert.Equal(image.Length, result.BytesWritten);
            image.Position = 0;
            MediaInfo frame = await MediaFile.ProbeAsync(image);
            Assert.Equal(32, frame.Image?.Width);
        }

        [Theory]
        [InlineData("Metadata", "cover.png")]
        [InlineData("Pdf", "report.pdf")]
        public async Task InspectsAndRendersNonVideoInput(string directory, string name)
        {
            using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", directory, name));
            MediaInfo info = await MediaFile.ProbeAsync(input);
            Assert.NotNull(info.Image);
            using MemoryStream output = new();
            VisualExportResult frame = await MediaFile.ExtractFrameAsync(input, output, options: new() { MaximumWidth = 128 });
            Assert.InRange(frame.Width, 1, 128);
            Assert.Equal(0, input.Position);
        }

        [Fact]
        public async Task AutomaticPdfPreviewKeepsSupportedContentWhenAFeatureIsOmitted()
        {
            byte[] inputBytes = PdfTestDocument.Create("/RelativeColorimetric ri 0 0 10 10 re f");
            List<string> warnings = [];
            using MemoryStream input = new(inputBytes);
            using MemoryStream output = new();
            VisualExportResult result = await MediaFile.ExtractFrameAsync(input, output, options: new()
            {
                MaximumWidth = 32,
                WarningHandler = warnings.Add
            });
            Assert.Equal(32, result.Width);
            Assert.Contains(warnings, warning => warning.Contains("Unsupported PDF feature omitted", StringComparison.Ordinal));
            Assert.NotEmpty(output.ToArray());
        }

        [Fact]
        public async Task ForwardOnlyInputIsConsumedOnceAndRemainsOpen()
        {
            using MemoryStream bytes = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            using MeshNonSeekableStream input = new(bytes);
            MediaInfo info = await MediaFile.ProbeAsync(input);
            Assert.Equal(2, info.Streams.Count);
            Assert.Equal(bytes.Length, bytes.Position);
            Assert.True(input.CanRead);
        }

        [Fact]
        public async Task InvalidDestinationAndCancellationLeaveInputUntouched()
        {
            using MemoryStream input = new();
            await Assert.ThrowsAsync<ArgumentException>(() => MediaFile.ExtractFrameAsync(input, input));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                MediaFile.ProbeAsync(input, new CancellationToken(true)).AsTask());
            Assert.True(input.CanRead);
            Assert.Equal(0, input.Position);
        }
    }
}
