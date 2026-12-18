// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    public class MediaFileConversionTests
    {
        [Theory]
        [InlineData(MediaOutputFormat.MpegTs, null, null, true, true)]
        [InlineData(MediaOutputFormat.MpegTs, 32, null, false, true)]
        [InlineData(MediaOutputFormat.MpegTs, null, 64000, true, false)]
        [InlineData(MediaOutputFormat.MpegTs, 32, 64000, false, false)]
        [InlineData(MediaOutputFormat.Mp4, null, null, true, true)]
        [InlineData(MediaOutputFormat.Mp4, 32, null, false, true)]
        [InlineData(MediaOutputFormat.Mp4, null, 64000, true, false)]
        [InlineData(MediaOutputFormat.M4a, null, null, null, true)]
        [InlineData(MediaOutputFormat.Mp3, null, null, null, false)]
        [InlineData(MediaOutputFormat.Wave, null, null, null, false)]
        public async Task ChoosesEachTrackIndependently(MediaOutputFormat format, int? width, int? rate,
            bool? video, bool? audio)
        {
            using MemoryStream input = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            using MemoryStream output = new();
            MediaConversionResult result = await MediaFile.ConvertAsync(input, output,
                new(format) { MaximumWidth = width, AudioBitRate = rate });
            Assert.Equal(new MediaConversionResult(video, audio), result);
            Assert.Equal(0, input.Position);
            output.Position = 0;
            MediaInfo info = await MediaFile.ProbeAsync(output);
            Assert.Equal(video.HasValue ? 2 : 1, info.Streams.Count);
            if (video.HasValue)
            {
                using MemoryStream image = new();
                VisualExportResult frame = await MediaFile.ExtractFrameAsync(output, image);
                Assert.Equal(width ?? 64, frame.Width);
            }
        }

        [Fact]
        public async Task NonAlignedCutEncodesAndDoesNotMutateTheSource()
        {
            using MemoryStream input = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            using MemoryStream output = new();
            MediaConversionResult result = await MediaFile.ConvertAsync(input, output, new(MediaOutputFormat.Mp4)
            {
                Start = TimeSpan.FromMilliseconds(153),
                Duration = TimeSpan.FromMilliseconds(500)
            });
            Assert.Equal(new MediaConversionResult(false, false), result);
            output.Position = 0;
            MediaInfo info = await MediaFile.ProbeAsync(output);
            Assert.Equal(2, info.Streams.Count);
            Assert.Equal(0, input.Position);
        }
    }
}
