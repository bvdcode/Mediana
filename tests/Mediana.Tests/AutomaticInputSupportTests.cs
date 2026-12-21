// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    public class AutomaticInputSupportTests
    {
        [Theory]
        [InlineData("Metadata", "covers.m4a")]
        [InlineData("Mp3", "stereo-vbr-cover.mp3")]
        public async Task EmbeddedCoverDoesNotBecomeAVideoTrack(string directory, string name)
        {
            using FileStream source = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", directory, name));
            MediaInfo info = await MediaFile.ProbeAsync(source);
            Assert.NotNull(info.PrimaryAudioStream);
            Assert.Null(info.PrimaryVideoStream);
            NotSupportedException frame = await Assert.ThrowsAsync<NotSupportedException>(() =>
                MediaFile.ExtractFrameAsync(source, Stream.Null));
            Assert.Contains("Frame extraction", frame.Message);
            Assert.Contains("video stream", frame.Message, StringComparison.OrdinalIgnoreCase);
            NotSupportedException hls = await Assert.ThrowsAsync<NotSupportedException>(() => MediaFile.OpenHlsAsync(source));
            Assert.Contains("HLS", hls.Message);
            Assert.Contains("video stream", hls.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, source.Position);
        }

        [Fact]
        public async Task AvcTransformBypassAllowsInspectionAndCopyButExplainsDecodeFailures()
        {
            using MemoryStream source = new(await Mp4TestData.ReadAsync("avc-diagnostics-bypass.mp4"));
            NotSupportedException frame = await Assert.ThrowsAsync<NotSupportedException>(() =>
                MediaFile.ExtractFrameAsync(source, Stream.Null));
            Assert.Contains("Frame extraction", frame.Message);
            Assert.Contains("stream 0", frame.Message);
            Assert.Contains("qpprime_y_zero_transform_bypass_flag", frame.Message);
            Assert.Equal("h264", (await MediaFile.ProbeAsync(source)).PrimaryVideoStream?.CodecId);

            await using (MediaHlsSession copy = await MediaFile.OpenHlsAsync(source))
            {
                Assert.True(copy.Plan.CopiesVideo);
                Assert.True((await copy.WriteSegmentAsync(0, Stream.Null)).ByteLength > 0);
            }
            NotSupportedException encode = await Assert.ThrowsAsync<NotSupportedException>(() =>
                MediaFile.OpenHlsAsync(source, new() { VideoQuantizer = 25 }));
            Assert.Contains("HLS", encode.Message);
            Assert.Contains("qpprime_y_zero_transform_bypass_flag", encode.Message);
            Assert.Equal(0, source.Position);
        }
    }
}
