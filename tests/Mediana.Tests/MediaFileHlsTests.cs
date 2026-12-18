// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class MediaFileHlsTests
    {
        [Theory]
        [InlineData(null, null, true, true)]
        [InlineData(32, null, false, true)]
        [InlineData(null, 64000, true, false)]
        [InlineData(32, 64000, false, false)]
        public async Task PlansPlaylistsAndWritesIndependentSegments(int? width, int? audioRate, bool copyVideo, bool copyAudio)
        {
            using MemoryStream input = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new()
            {
                SegmentDuration = TimeSpan.FromMilliseconds(500),
                MaximumWidth = width,
                AudioBitRate = audioRate
            });
            Assert.Equal(copyVideo, session.Plan.CopiesVideo);
            Assert.Equal(copyAudio, session.Plan.CopiesAudio);
            Assert.True(session.SegmentCount > 1);
            Assert.Contains("BANDWIDTH=", await session.CreateMasterPlaylistAsync());
            Assert.Contains("index.m3u8", await session.CreateMasterPlaylistAsync());
            Assert.Contains("v/0.ts", session.CreateMediaPlaylist(i => $"v/{i}.ts"));
            byte[] last = await ReadAsync(session.SegmentCount - 1);
            await ReadAsync(0);
            Assert.Equal(last, await ReadAsync(session.SegmentCount - 1));
            Assert.Equal(0, input.Position);

            async Task<byte[]> ReadAsync(int number)
            {
                using MemoryStream output = new();
                HlsMediaSegment segment = await session.WriteSegmentAsync(number, output);
                Assert.Equal(output.Length, segment.ByteLength);
                output.Position = 0;
                using MemoryStream image = new();
                VisualExportResult frame = await MediaFile.ExtractFrameAsync(output, image);
                Assert.Equal(width ?? 64, frame.Width);
                return output.ToArray();
            }
        }

        [Fact]
        public async Task MissingAudioDoesNotRetryWithThePacketIndex()
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "avc-unknown-display-unit.mkv"));
            using MeteredReadStream reference = new(data);
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(reference, new() { IncludeAudio = false });
            Assert.IsType<HlsDeferredVodPlan>(session.Plan);

            using MeteredReadStream input = new(data);
            List<string> warnings = [];
            NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() =>
                MediaFile.OpenHlsAsync(input, new() { AudioBitRate = 64000, WarningHandler = warnings.Add }));
            Assert.Contains("requires an audio stream", error.Message);
            Assert.Empty(warnings);
            Assert.InRange(input.ReadCalls, 1, reference.ReadCalls);
            Assert.InRange(input.BytesRead, 1, reference.BytesRead);
            Assert.Equal(0, input.Position);
        }

        [Fact]
        public async Task SparseIndexCanServeMatroskaWithoutAnExplicitReader()
        {
            using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "avc-aac-attachment.mkv"));
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input);
            Assert.IsType<HlsDeferredVodPlan>(session.Plan);
            Assert.True(session.Plan.CopiesVideo);
            Assert.True(session.Plan.CopiesAudio);
            await session.WriteSegmentAsync(0, Stream.Null);
            Assert.Equal(0, input.Position);
        }

        [Fact]
        public async Task HardLimitCanSelectVideoEncodingAndSessionBorrowsInput()
        {
            using MemoryStream input = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new()
            {
                IncludeAudio = false,
                MaximumSegmentDuration = TimeSpan.FromMilliseconds(301)
            });
            await using (session)
            {
                Assert.False(session.Plan.CopiesVideo);
                Assert.False(session.Plan.CopiesAudio);
                await session.WriteSegmentAsync(0, Stream.Null);
                await Assert.ThrowsAsync<ArgumentException>(() => session.WriteSegmentAsync(0, input).AsTask());
            }
            Assert.True(input.CanRead);
            Assert.Throws<ObjectDisposedException>(() => session.CreateMediaPlaylist());
        }
    }
}
