// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Codecs.Mp3;
using Mediana.Containers;
using Mediana.Containers.Avi;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class HlsVodPlanTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData(4096)]
        public async Task ExplicitColorInterpretationAlwaysRequiresVideoEncoding(int? width)
        {
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                .AddVideoDecoder(new H264DecoderFactory()).Build();
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            await using ContainerSession container = await engine.OpenContainerAsync(source);
            HlsVodOptions options = new()
            {
                AvcPreparation = new(engine)
                {
                    Preparation = new()
                    {
                        MaximumWidth = width,
                        SourceColorInterpretation = new(ColorPrimaries.Bt709, TransferFunction.Bt709,
                            MatrixCoefficients.Bt709, ColorRange.Limited, ChromaLocation.Left)
                    }
                }
            };
            HlsVodPlan plan = await HlsVodPlanner.CreateAsync(container, options);
            Assert.False(plan.CopiesVideo);
            Assert.Contains("color", plan.VideoCopyRestriction);
            await plan.WriteSegmentAsync(0, Stream.Null);
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                HlsVodPlanner.CreateAsync(container, options with { VideoMode = HlsTrackMode.Copy }));
        }

        [Fact]
        public async Task HardLimitsRejectUnsafeCopyAndSelectFrameAlignedVideoEncoding()
        {
            MediaBufferAllocator allocator = new(32 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
            {
                VideoFormat video = new(64, 48, VideoPixelFormat.Yuv420P8,
                    new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709, ColorRange.Limited, ChromaLocation.Left), new(1, 1));
                HlsVodOptions options = new()
                {
                    MaximumSegmentDuration = new(301, new(1, 1000)),
                    VideoEncoding = new(new H264DecoderFactory(), video)
                };
                await Assert.ThrowsAsync<NotSupportedException>(() =>
                    HlsVodPlanner.CreateAsync(reader, allocator, options with { VideoMode = HlsTrackMode.Copy }).AsTask());
                HlsVodPlan plan = await HlsVodPlanner.CreateAsync(reader, allocator, options);
                Assert.False(plan.CopiesVideo);
                Assert.Contains("duration", plan.VideoCopyRestriction);
                Assert.All(plan.Segments, segment => Assert.InRange(segment.Duration.Value, 1, 27090));
                await plan.WriteSegmentAsync(plan.Segments.Count - 1, Stream.Null);
                HlsVodOptions tiny = options with { MaximumSegmentDuration = null, Transport = new() { MaximumOutputBytes = 188 } };
                await Assert.ThrowsAsync<NotSupportedException>(() =>
                    HlsVodPlanner.CreateAsync(reader, allocator, tiny with { VideoMode = HlsTrackMode.Copy }).AsTask());
                HlsVodPlan bounded = await HlsVodPlanner.CreateAsync(reader, allocator, tiny);
                Assert.False(bounded.CopiesVideo);
                Assert.Contains("byte limit", bounded.VideoCopyRestriction);
                using MemoryStream output = new();
                await Assert.ThrowsAsync<InvalidDataException>(() => bounded.WriteSegmentAsync(0, output).AsTask());
                Assert.InRange(output.Length, 0, 188);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ProbedContainerKeepsItsCursorAndLifetimeWhenPlanningAndServing()
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                .AddContainer(new MatroskaReaderFactory())
                .Build();
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            HlsVodPlan plan;
            await using (ContainerSession container = await engine.OpenContainerAsync(source, allocator, new()))
            {
                plan = await HlsVodPlanner.CreateAsync(container, new()
                {
                    AudioStreamIndex = 1,
                    Planning = new() { TargetDuration = new(2, new(1, 1)) }
                });
                Assert.True(plan.Segments.Count > 1);
                await plan.WriteSegmentAsync(plan.Segments.Count - 1, Stream.Null);
                using MediaPacket initial = Assert.IsType<MediaPacket>(await container.ReadPacketAsync());
                await using Mp4Reader reference = await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie });
                using MediaPacket expected = Assert.IsType<MediaPacket>(await reference.ReadPacketAsync());
                Assert.Equal(expected.Data.ToArray(), initial.Data.ToArray());
                Assert.Equal(expected.PresentationTime, initial.PresentationTime);
            }
            await Assert.ThrowsAsync<ObjectDisposedException>(() => plan.WriteSegmentAsync(0, Stream.Null).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("Avi/h264-annexb.avi", null)]
        [InlineData("Avi/h264-avcc.avi", null)]
        [InlineData("Matroska/avc-aac-attachment.mkv", 1)]
        [InlineData("Mp4/avc-mp3-44.mp4", 1)]
        [InlineData("Mp4/avc-aac-on-demand.mp4", 1)]
        public async Task CopiesIndexedPicturesInAnyOrderWithoutReadingOtherWindows(string file, int? audio)
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", file));
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(input);
            await using (IIndexedPacketTimingReader reader = Path.GetExtension(file) switch
            {
                ".avi" => await AviReader.OpenAsync(source, allocator),
                ".mkv" => await MatroskaReader.OpenAsync(source, allocator),
                ".mp4" => await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie }),
                _ => throw new InvalidOperationException()
            })
            {
                HlsVodPlan plan = await HlsVodPlanner.CreateAsync(reader, allocator, new()
                {
                    AudioStreamIndex = audio,
                    Planning = new() { TargetDuration = new(1, new(1, 1)) }
                });
                Assert.True(plan.CopiesVideo);
                Assert.Equal(audio.HasValue, plan.CopiesAudio);
                Assert.Equal(reader.GetPacketCount(0), plan.Segments.Sum(item => item.VideoPackets!.Value.PacketCount));
                if (audio.HasValue)
                {
                    Assert.Equal(reader.GetPacketCount(1), plan.Segments.Sum(item => item.AudioPackets!.Value.PacketCount));
                }
                source.Reads.Clear();
                string playlist = plan.CreateMediaPlaylist(i => $"segment/{i}.ts?key=one");
                Assert.Equal(!audio.HasValue, playlist.Contains("#EXT-X-INDEPENDENT-SEGMENTS", StringComparison.Ordinal));
                Assert.DoesNotContain("#EXT-X-DISCONTINUITY", playlist);
                Assert.Contains("segment/0.ts?key=one", playlist);
                string master = await plan.CreateMasterPlaylistAsync("q/main.m3u8");
                Assert.Contains("BANDWIDTH=", master);
                Assert.Contains("AVERAGE-BANDWIDTH=", master);
                Assert.Contains(plan.Codecs, master);
                Assert.Empty(source.Reads);
                byte[]? last = null;
                foreach (int number in Enumerable.Range(0, plan.Segments.Count).Reverse().Append(plan.Segments.Count - 1))
                {
                    source.Reads.Clear();
                    using MemoryStream output = new();
                    HlsMediaSegment written = await plan.WriteSegmentAsync(number, output);
                    HlsVodSegment planned = plan.Segments[number];
                    Assert.Equal(written.ByteLength, output.Length);
                    Assert.True(planned.Size.GuaranteesFit(planned.Size.MaximumBytes!.Value));
                    Assert.InRange(output.Length, 188, planned.Size.MaximumBytes.Value);
                    Assert.Equal(0, output.Length % 188);
                    Assert.Equal(0x47, output.GetBuffer()[0]);
                    Assert.Equal(planned.VideoPackets!.Value.PacketCount + (planned.AudioPackets?.PacketCount ?? 0), source.Reads.Count);
                    if (number == plan.Segments.Count - 1)
                    {
                        if (last is not null) { Assert.Equal(last, output.ToArray()); }
                        last = output.ToArray();
                    }
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(true, null)]
        [InlineData(false, 1)]
        public async Task AudioRestrictionsOnlyConvertTheSelectedSoundTrack(bool requireAac, int? channels)
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("avc-mp3-44.mp4"));
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
            {
                MediaTimeRange range = ((IContainerPresentationReader)reader).GetPresentationRange(1)!.Value;
                AudioFormat pcm = new(44100, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved, "front-left", "front-right");
                HlsVodOptions options = new()
                {
                    RequireAac = requireAac,
                    AudioEncoding = new(1, new Mp3DecoderFactory(), pcm, range, new() { BitRate = 64000 }, channels),
                    Planning = new() { TargetDuration = new(2, new(1, 1)) }
                };
                await Assert.ThrowsAsync<NotSupportedException>(() =>
                    HlsVodPlanner.CreateAsync(reader, allocator, options with { AudioMode = HlsTrackMode.Copy }).AsTask());
                HlsVodPlan plan = await HlsVodPlanner.CreateAsync(reader, allocator, options);
                Assert.True(plan.CopiesVideo);
                Assert.False(plan.CopiesAudio);
                Assert.NotNull(plan.AudioCopyRestriction);
                Assert.Contains("mp4a.40.2", plan.Codecs);
                foreach (HlsVodSegment segment in plan.Segments.Reverse())
                {
                    HlsMediaSegment written = await plan.WriteSegmentAsync(segment.Number, Stream.Null);
                    Assert.InRange(written.ByteLength, 188, segment.Size.MaximumBytes!.Value);
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task EachTrackCanBeEncodedIndependently(bool encodeVideo, bool encodeAudio)
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
            {
                MediaTimeRange presentation = ((IContainerPresentationReader)reader).GetPresentationRange(1)!.Value;
                VideoFormat video = new(64, 48, VideoPixelFormat.Yuv420P8,
                    new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709, ColorRange.Limited, ChromaLocation.Left), new(1, 1));
                AudioFormat audio = new(48000, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved, "front-center");
                HlsVodOptions options = new()
                {
                    Planning = new() { TargetDuration = new(1, new(1, 1)) },
                    VideoEncoding = new(new H264DecoderFactory(), video) { Preparation = new() { MaximumWidth = encodeVideo ? 32 : 64 } },
                    AudioEncoding = new(1, new AacDecoderFactory(), audio, presentation, new() { BitRate = 64000 }),
                    AudioMode = encodeAudio ? HlsTrackMode.Encode : HlsTrackMode.Automatic
                };
                HlsVodPlan plan = await HlsVodPlanner.CreateAsync(reader, allocator, options);
                Assert.Equal(!encodeVideo, plan.CopiesVideo);
                Assert.Equal(!encodeAudio, plan.CopiesAudio);
                if (encodeVideo)
                {
                    Assert.All(plan.Segments, item => Assert.Null(item.Size.MaximumBytes));
                    Assert.Throws<NotSupportedException>(() => plan.CreateMasterPlaylist("master.m3u8"));
                    Assert.Contains("AVERAGE-BANDWIDTH=", await plan.CreateMasterPlaylistAsync("master.m3u8"));
                    Assert.Equal(1, plan.CalculateBandwidth().MeasuredSegments);
                }
                else
                {
                    Assert.All(plan.Segments, item => Assert.True(item.Size.MaximumBytes > 0));
                    Assert.Contains("BANDWIDTH=", await plan.CreateMasterPlaylistAsync("master.m3u8"));
                }
                VerifyExplicitRates(plan);
                Assert.Contains("#EXT-X-DISCONTINUITY", plan.CreateMediaPlaylist(i => $"{i}.ts"));
                using MemoryStream first = new();
                using MemoryStream again = new();
                int number = plan.Segments.Count - 1;
                source.Reads.Clear();
                await plan.WriteSegmentAsync(number, first);
                byte[] expected = first.ToArray();
                AssertInitialDiscontinuities(expected);
                Assert.True(source.Reads.Sum(read => read.Length) < source.Length / 2);
                await plan.WriteSegmentAsync(0, Stream.Null);
                await plan.WriteSegmentAsync(number, again);
                Assert.Equal(expected, again.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void AssertInitialDiscontinuities(ReadOnlySpan<byte> segment)
        {
            HashSet<int> seen = [];
            while (!segment.IsEmpty)
            {
                ReadOnlySpan<byte> packet = segment[..188];
                int pid = ((packet[1] & 0x1f) << 8) | packet[2];
                bool hasFlags = (packet[3] & 0x20) != 0 && packet[4] > 0;
                Assert.Equal(seen.Add(pid), hasFlags && (packet[5] & 0x80) != 0);
                segment = segment[188..];
            }
            Assert.True(seen.SetEquals([0, 0x1000, 0x100, 0x101]));
        }

        private static void VerifyExplicitRates(HlsVodPlan plan) =>
            Assert.Contains("BANDWIDTH=500000,AVERAGE-BANDWIDTH=400000", plan.CreateMasterPlaylist("vod.m3u8", 500000, 400000));
    }
}
