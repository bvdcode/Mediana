// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class AutomaticInputTrackTests
    {
        private const long Budget = 32L * 1024 * 1024;

        [Theory]
        [InlineData("Matroska", "movie-two-audio.mkv", 3, 160)]
        [InlineData("Matroska", "avc-aac-attachment.mkv", 2, 64)]
        [InlineData("Mp4", "avc-aac-on-demand.mp4", 2, 64)]
        public async Task ProbeFrameAndHlsAgreeOnOriginalTracks(string directory, string name, int count, int width)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", directory, name));
            using MemoryStream source = new([7, 8, 9, .. bytes]) { Position = 3 };
            MediaInfo info = await MediaFile.ProbeAsync(source, new MediaOpenOptions { BufferBudgetBytes = Budget });
            Assert.Equal(count, info.Streams.Count);
            Assert.NotNull(info.PrimaryVideoStream);
            Assert.NotNull(info.PrimaryAudioStream);
            Assert.Same(info.Streams[0], info.PrimaryVideoStream);
            Assert.Same(info.Streams[1], info.PrimaryAudioStream);
            Assert.Equal(MediaKind.Video, info.PrimaryVideoStream.Kind);
            Assert.Equal(MediaKind.Audio, info.PrimaryAudioStream.Kind);

            using MemoryStream image = new();
            VisualExportResult frame = await MediaFile.ExtractFrameAsync(source, image, options: new() { BufferBudgetBytes = Budget });
            Assert.Equal(width, frame.Width);
            Assert.Equal(info.PrimaryVideoStream.StreamIndex, frame.StreamIndex);
            await using MediaHlsSession hls = await MediaFile.OpenHlsAsync(source, new() { BufferBudgetBytes = Budget });
            Assert.Equal(frame.StreamIndex, hls.VideoStream.StreamIndex);
            Assert.Equal(info.PrimaryAudioStream.StreamIndex, hls.AudioStream?.StreamIndex);
            Assert.Equal(info.PrimaryVideoStream.TimeBase, hls.VideoStream.TimeBase);
            Assert.True(hls.Plan.CopiesVideo);
            using MemoryStream output = new();
            HlsMediaSegment segment = await hls.WriteSegmentAsync(0, output);
            Assert.Equal(frame.FirstTimestamp, segment.Start);
            Assert.Equal(3, source.Position);
            Assert.InRange(hls.AllocatedBufferBytes, 1, Budget);
        }

        [Fact]
        public async Task VideoSelectionKeepsOriginalIndicesAndTrackDelays()
        {
            byte[] movie = Mp4EditTestData.Replace(await Mp4TestData.ReadAsync("avc-tail.mov"),
                false, (1, -1, 65536), (1200, 0, 65536));
            int track = Mp4TestData.PayloadOffset(movie, "trak") - 8;
            int length = BinaryPrimitives.ReadInt32BigEndian(movie.AsSpan(track));
            byte[] second = movie.AsSpan(track, length).ToArray();
            Mp4TestData.SetUInt32(second, "tkhd", 12, 2);
            Mp4TestData.SetUInt32(second, "elst", 8, 100);
            int parent = Mp4TestData.PayloadOffset(movie, "moov") - 8;
            int size = BinaryPrimitives.ReadInt32BigEndian(movie.AsSpan(parent));
            BinaryPrimitives.WriteInt32BigEndian(movie.AsSpan(parent), size + length);
            int end = track + length;
            using MemoryStream input = new([.. movie.AsSpan(0, end), .. second, .. movie.AsSpan(end)]);
            MediaInfo info = await MediaFile.ProbeAsync(input);
            Assert.Equal(2, info.Streams.Count);
            Assert.Same(info.Streams[0], info.PrimaryVideoStream);
            foreach (int? selection in new int?[] { null, 1 })
            {
                VisualExportResult frame = await MediaFile.ExtractFrameAsync(input, Stream.Null, options: new() { StreamIndex = selection });
                await using MediaHlsSession hls = await MediaFile.OpenHlsAsync(input, new() { VideoStreamIndex = selection });
                Assert.Equal(selection ?? 0, frame.StreamIndex);
                Assert.Equal(frame.StreamIndex, hls.VideoStream.StreamIndex);
                Assert.Equal(new MediaTimestamp(selection is null ? 1 : 100, new(1, 1000)), frame.FirstTimestamp);
                Assert.Equal(frame.FirstTimestamp, (await hls.WriteSegmentAsync(0, Stream.Null)).Start);
            }
        }

        [Fact]
        public async Task ExplicitAudioSelectionDoesNotChangeTheDefault()
        {
            using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "movie-two-audio.mkv"));
            await using (MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new() { AudioStreamIndex = 2 }))
            {
                Assert.Equal(2, session.AudioStream?.StreamIndex);
                Assert.Equal(0, session.VideoStream.StreamIndex);
            }
            Assert.Equal(1, (await MediaFile.ProbeAsync(input)).PrimaryAudioStream?.StreamIndex);
            await using MediaHlsSession silent = await MediaFile.OpenHlsAsync(input, new() { IncludeAudio = false });
            Assert.Null(silent.AudioStream);
        }
    }
}
