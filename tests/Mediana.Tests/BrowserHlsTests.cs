// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class BrowserHlsTests
    {
        [Theory]
        [InlineData("avc-high10-cabac.mp4", false, false)]
        [InlineData("avc-high422-cabac.mp4", false, false)]
        [InlineData("avc-444-8-cabac-i.mp4", false, false)]
        [InlineData("avc-aac-51.mp4", true, false)]
        [InlineData("avc-aac.mp4", true, true)]
        public async Task BrowserRenditionPreparesOnlyIncompatibleTracks(string file, bool copyVideo, bool copyAudio)
        {
            using MemoryStream input = new(await Mp4TestData.ReadAsync(file));
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new() { BrowserCompatible = true });
            Assert.Equal(copyVideo, session.Plan.CopiesVideo);
            Assert.Equal(copyAudio, session.Plan.CopiesAudio);
            string master = await session.CreateMasterPlaylistAsync();
            Assert.Contains("avc1.", master);
            using MemoryStream transport = new();
            await session.WriteSegmentAsync(0, transport);
            transport.Position = 0;
            MediaInfo info = await MediaFile.ProbeAsync(transport);
            EncodedStreamInfo video = Assert.Single(info.Streams, item => item.Kind == MediaKind.Video);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(info.StreamMetadata[video.StreamIndex]);
            H264SequenceMetadata picture = Assert.IsType<H264SequenceMetadata>(Assert.Single(metadata.Configurations));
            Assert.True(picture.FrameMbsOnly);
            Assert.Equal(8, picture.LumaBitDepth);
            Assert.Equal(VideoChromaSampling.Sampling420, picture.ChromaSampling);
            if (copyVideo)
            {
                EncodedStreamInfo audio = Assert.Single(info.Streams, item => item.Kind == MediaKind.Audio);
                Assert.Equal("aac", audio.CodecId);
                AudioStreamMetadata audioInfo = Assert.IsAssignableFrom<AudioStreamMetadata>(info.StreamMetadata[audio.StreamIndex]);
                Assert.InRange(audioInfo.ChannelCount, 1, 2);
            }
            else
            {
                Assert.Single(info.Streams);
            }
        }

        [Fact]
        public async Task High444CanStillBeCopiedOutsideTheBrowserProfile()
        {
            using MemoryStream input = new(await Mp4TestData.ReadAsync("avc-444-8-cabac-i.mp4"));
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input);
            Assert.True(session.Plan.CopiesVideo);
            await session.WriteSegmentAsync(0, Stream.Null);
        }

        [Fact]
        public async Task ProResBrowserRenditionUsesPictureCadenceWithAFineMediaClock()
        {
            using MemoryStream input = new(await Mp4TestData.ReadAsync("prores-fine-clock.mov"));
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new() { BrowserCompatible = true });
            Assert.False(session.Plan.CopiesVideo);
            using MemoryStream output = new();
            HlsMediaSegment segment = await session.WriteSegmentAsync(0, output);
            Assert.Equal(new MediaDuration(45000, new(1, 90000)), segment.Duration);
            output.Position = 0;
            MediaInfo result = await MediaFile.ProbeAsync(output);
            Assert.Equal("h264", Assert.Single(result.Streams).CodecId);
        }
    }
}
