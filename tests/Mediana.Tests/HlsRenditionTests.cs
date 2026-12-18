// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class HlsRenditionTests
    {
        private static string Root => Path.Combine(AppContext.BaseDirectory, "Data", "Mp4");
        [Fact]
        public Task PublicPipelineCreatesAlignedVariantsAndOwnsConsumedFrames() => HlsRenditionTestInput.VerifyAsync(Root);

        [Fact]
        public Task PublicPipelineClipsOverlappingDurationsAndReleasesLookahead() => HlsRenditionTestInput.VerifyOverlappingDurationsAsync(Root);
        [Fact]
        public Task PublicPipelineRoutesSeparateAudioProfiles() => HlsRenditionTestInput.VerifySeparateAudioAsync(Root);
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task FailureAndCancellationReleaseWritersAndBorrowInput(bool cancel) => HlsRenditionTestInput.VerifyFailureAsync(Root, cancel);

        [Theory]
        [InlineData(8, false, false)]
        [InlineData(3, true, false)]
        [InlineData(8, true, false)]
        [InlineData(8, true, true)]
        public async Task DelayedVideoKeepsAudioInDecodeOrderThroughTheFinalSegment(int frames, bool multiple, bool separate)
        {
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                .AddContainer(new MpegTsReaderFactory())
                .AddVideoDecoder(new H264DecoderFactory()).AddAudioDecoder(new AacDecoderFactory()).Build();
            MediaBufferAllocator allocator = new(32 * 1024 * 1024);
            await using ReadOnlyMemoryByteSource source = new(await Mp4TestData.ReadAsync("avc-aac.mp4"));
            await using VideoSession video = await engine.OpenVideoAsync(source, 0);
            H264EncoderOptions delayed = new() { EntropyCoding = H264EntropyCoding.Cabac, MotionSearchRange = 0, TemporalQuantization = true };
            HlsRenditionOptions options = new()
            {
                VideoProfiles = multiple ? [new(64, delayed), new(32, delayed with { TemporalQuantization = false })] : [new(64, delayed)],
                SeparateAudio = separate,
                TargetDuration = new(500, new(1, 1000))
            };
            HlsPackageTestOutput output = new();
            await using (HlsAacAudioSource audio = await HlsAacAudioSource.OpenAsync(engine, source, 1,
                multiple && !separate ? [64000, 64000] : [64000], null, allocator))
            {
                HlsEncodingResult result = await HlsRenditionEncoder.EncodeAsync(ReadFramesAsync(), video.Stream, output, options, allocator, audio);
                Assert.Equal(frames, result.InputFrames);
                Assert.Equal(76, result.AudioPackets);
                Assert.Equal(frames == 8 ? 3 : 1, result.SegmentsPerRendition);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            foreach (HlsVideoProfile profile in options.VideoProfiles)
            {
                await CheckPacketsAsync($"variant-{profile.MaximumWidth}", frames, separate ? 0 : 76);
            }
            if (separate)
            {
                await CheckPacketsAsync("audio-0", 0, 76);
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            async IAsyncEnumerable<VideoFrame> ReadFramesAsync()
            {
                for (int index = 0; index < frames; index++)
                {
                    yield return Assert.IsType<VideoFrame>(await video.ReadFrameAsync());
                }
            }

            async Task CheckPacketsAsync(string rendition, int expectedVideo, int expectedAudio)
            {
                int pictures = 0;
                int sound = 0;
                bool equalTime = false;
                MediaTimestamp? previous = null;
                foreach (MemoryStream segment in output.Segments.Where(item => item.Key.Rendition == rendition)
                    .OrderBy(item => item.Key.Number).Select(item => item.Value))
                {
                    await using ReadOnlyMemoryByteSource bytes = new(segment.ToArray());
                    await using ContainerSession ts = await engine.OpenContainerAsync(bytes, allocator, new());
                    while (await ts.ReadPacketAsync() is MediaPacket packet)
                    {
                        using (packet)
                        {
                            MediaKind kind = ts.Streams[packet.StreamIndex].Kind;
                            MediaTimestamp time = packet.DecodeTime!.Value;
                            Assert.Equal(time, packet.PresentationTime);
                            if (previous is MediaTimestamp prior)
                            {
                                Assert.True(time.CompareTo(prior) >= 0);
                                if (time == prior)
                                {
                                    Assert.Equal(MediaKind.Audio, kind);
                                    equalTime = true;
                                }
                            }
                            previous = time;
                            switch (kind)
                            {
                                case MediaKind.Video: pictures++; break;
                                case MediaKind.Audio: sound++; break;
                                default: throw new InvalidDataException("Unexpected transport stream track.");
                            }
                        }
                    }
                }
                Assert.Equal(expectedVideo, pictures);
                Assert.Equal(expectedAudio, sound);
                Assert.Equal(!separate, equalTime);
            }
        }
    }
}
