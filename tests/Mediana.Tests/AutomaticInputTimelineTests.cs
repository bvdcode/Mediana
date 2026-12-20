// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Timing;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class AutomaticInputTimelineTests
    {
        private const int UnitRate = 65536;

        [Fact]
        public async Task DelayThatRequiresANewClockSurvivesProbeFrameAndStreamCopy()
        {
            using MemoryStream source = new(Mp4EditTestData.Replace(await Mp4TestData.ReadAsync("avc-tail.mov"),
                false, (1, -1, UnitRate), (1200, 0, UnitRate)));
            MediaInfo info = await MediaFile.ProbeAsync(source);
            MediaTimeRange range = new(Milliseconds(1), Milliseconds(1201));
            Assert.Equal(range, info.Container?.StreamInfo?[0].PresentationRange);
            Assert.Equal(new TimeBase(1, 256000), info.PrimaryVideoStream?.TimeBase);
            VisualExportResult first = await MediaFile.ExtractFrameAsync(source, Stream.Null);
            Assert.Equal(range.Start, first.FirstTimestamp);
            VisualExportResult second = await MediaFile.ExtractFrameAsync(source, Stream.Null, TimeSpan.FromMilliseconds(2));
            Assert.Equal(Milliseconds(201), second.FirstTimestamp);
            await using MediaHlsSession hls = await MediaFile.OpenHlsAsync(source);
            Assert.True(hls.Plan.CopiesVideo);
            Assert.Equal(info.PrimaryVideoStream?.TimeBase, hls.VideoStream.TimeBase);
            HlsMediaSegment segment = await hls.WriteSegmentAsync(0, Stream.Null);
            Assert.Equal(range.Start, segment.Start);
        }

        [Fact]
        public async Task TrimmedTrackNeverExportsHiddenPictures()
        {
            using MemoryStream source = new(Mp4EditTestData.Replace(await Mp4TestData.ReadAsync("avc-tail.mov"),
                false, (100, -1, UnitRate), (400, 2048, UnitRate)));
            MediaInfo info = await MediaFile.ProbeAsync(source);
            MediaTimeRange range = new(Milliseconds(100), Milliseconds(500));
            Assert.Equal(range, info.Container?.StreamInfo?[0].PresentationRange);
            VisualExportResult frame = await MediaFile.ExtractFrameAsync(source, Stream.Null);
            Assert.Equal(range.Start, frame.FirstTimestamp);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                MediaFile.ExtractFrameAsync(source, Stream.Null, TimeSpan.FromMilliseconds(500)));
            await using MediaHlsSession hls = await MediaFile.OpenHlsAsync(source);
            Assert.False(hls.Plan.CopiesVideo);
            HlsMediaSegment segment = await hls.WriteSegmentAsync(0, Stream.Null);
            Assert.Equal(range.Start, segment.Start);
            Assert.Equal(Milliseconds(400), new MediaTimestamp(segment.Duration.Value, segment.Duration.TimeBase));
        }

        [Fact]
        public async Task MidPictureEditClipsTheOpeningFrameAndKeepsLaterTimestamps()
        {
            byte[] original = await Mp4TestData.ReadAsync("avc-tail.mov");
            using MemoryStream reference = new(original);
            using MemoryStream expected = new();
            await MediaFile.ExtractFrameAsync(reference, expected);
            using MemoryStream source = new(Mp4EditTestData.Replace(original, false, (400, 1024, UnitRate)));
            using MemoryStream image = new();
            VisualExportResult first = await MediaFile.ExtractFrameAsync(source, image);
            Assert.Equal(expected.ToArray(), image.ToArray());
            Assert.Equal(Milliseconds(0), first.FirstTimestamp);
            MediaDuration duration = Assert.IsType<MediaDuration>(first.ProcessedDuration);
            Assert.Equal(Milliseconds(100), new MediaTimestamp(duration.Value, duration.TimeBase));
            VisualExportResult next = await MediaFile.ExtractFrameAsync(source, Stream.Null, TimeSpan.FromMilliseconds(1));
            Assert.Equal(Milliseconds(100), next.FirstTimestamp);
            await using MediaHlsSession hls = await MediaFile.OpenHlsAsync(source);
            HlsMediaSegment segment = await hls.WriteSegmentAsync(0, Stream.Null);
            Assert.Equal(first.FirstTimestamp, segment.Start);
            Assert.Equal(Milliseconds(400), new MediaTimestamp(segment.Duration.Value, segment.Duration.TimeBase));
        }

        [Fact]
        public async Task FinalPartialPictureKeepsStreamCopyAndLimitsThePlaylist()
        {
            using MemoryStream source = new(Mp4EditTestData.Replace(await Mp4TestData.ReadAsync("avc-tail.mov"),
                false, (1100, 0, UnitRate)));
            VisualExportResult frame = await MediaFile.ExtractFrameAsync(source, Stream.Null, TimeSpan.FromSeconds(1));
            MediaDuration duration = Assert.IsType<MediaDuration>(frame.ProcessedDuration);
            Assert.Equal(Milliseconds(100), new MediaTimestamp(duration.Value, duration.TimeBase));
            await using MediaHlsSession hls = await MediaFile.OpenHlsAsync(source);
            Assert.True(hls.Plan.CopiesVideo);
            HlsMediaSegment segment = await hls.WriteSegmentAsync(0, Stream.Null);
            Assert.Equal(Milliseconds(1100), new MediaTimestamp(segment.Duration.Value, segment.Duration.TimeBase));
        }

        [Fact]
        public async Task NonlinearEditsKeepNativeMetadataAndReportTheTimelineRestriction()
        {
            using MemoryStream source = new(Mp4EditTestData.Replace(await Mp4TestData.ReadAsync("avc-tail.mov"),
                false, (600, 0, UnitRate), (600, 0, UnitRate)));
            MediaInfo info = await MediaFile.ProbeAsync(source);
            Assert.Equal("h264", info.PrimaryVideoStream?.CodecId);
            ContainerStreamInfo track = Assert.IsType<ContainerStreamInfo>(info.Container?.StreamInfo?[0]);
            Assert.Null(track.PresentationRange);
            Assert.NotNull(track.PresentationRestriction);
            NotSupportedException frame = await Assert.ThrowsAsync<NotSupportedException>(() =>
                MediaFile.ExtractFrameAsync(source, Stream.Null));
            NotSupportedException hls = await Assert.ThrowsAsync<NotSupportedException>(() => MediaFile.OpenHlsAsync(source));
            Assert.Contains(track.PresentationRestriction, frame.Message);
            Assert.Contains(track.PresentationRestriction, hls.Message);
        }

        private static MediaTimestamp Milliseconds(int value) => new(value, new(1, 1000));
    }
}
