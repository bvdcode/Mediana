// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class AutomaticInputBudgetTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(512 * 1024)]
        public async Task InputCacheAndParsingShareOneBudgetPerOperation(long limit)
        {
            using MemoryStream source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            using MemoryStream output = new();
            MediaMemoryLimitException probe = await Assert.ThrowsAsync<MediaMemoryLimitException>(() =>
                MediaFile.ProbeAsync(source, new() { BufferBudgetBytes = limit }).AsTask());
            MediaMemoryLimitException frame = await Assert.ThrowsAsync<MediaMemoryLimitException>(() =>
                MediaFile.ExtractFrameAsync(source, output, options: new() { BufferBudgetBytes = limit }));
            MediaMemoryLimitException hls = await Assert.ThrowsAsync<MediaMemoryLimitException>(() =>
                MediaFile.OpenHlsAsync(source, new() { BufferBudgetBytes = limit }));
            Assert.All(new[] { probe, frame, hls }, error => Assert.Equal(limit, error.LimitBytes));
            Assert.Equal(0, source.Position);
            Assert.Equal(0, output.Length);
        }

        [Fact]
        public async Task InvalidOrInsufficientSpoolBudgetDoesNotConsumeForwardInput()
        {
            using MemoryStream bytes = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            using MeshNonSeekableStream input = new(bytes);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                MediaFile.ProbeAsync(input, new MediaOpenOptions { BufferBudgetBytes = 0 }).AsTask());
            await Assert.ThrowsAsync<MediaMemoryLimitException>(() =>
                MediaFile.ExtractFrameAsync(input, Stream.Null, options: new() { BufferBudgetBytes = 1 }));
            await Assert.ThrowsAsync<MediaMemoryLimitException>(() =>
                MediaFile.ProbeAsync(input, new() { BufferBudgetBytes = 256 * 1024 }).AsTask());
            Assert.Equal(0, bytes.Position);
            Assert.True(input.CanRead);
        }

        [Fact]
        public async Task ProbeHonorsInspectionLimitsWithoutAffectingSubsequentOperations()
        {
            using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "Metadata", "cover.png"));
            MediaOpenOptions options = new() { MaxImageInputBytes = 1 };
            await Assert.ThrowsAsync<NotSupportedException>(() => MediaFile.ProbeAsync(input, options).AsTask());
            Assert.NotNull((await MediaFile.ProbeAsync(input, default)).Image);
            Assert.Equal(0, input.Position);
        }
    }
}
