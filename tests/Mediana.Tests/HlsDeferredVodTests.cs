// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Mp3;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;
using Mediana.Streaming.Hls;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class HlsDeferredVodTests
    {
        [Fact]
        public async Task AutomaticLimitsScreenCuesAndRetainGlobalNumbersWhenReopeningWindows()
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            using MemoryStream file = new(await VideoAsync(allocator, largeCluster: 12));
            MediaHlsOptions settings = new()
            {
                MaximumSegmentBytes = 1024 * 1024,
                MaximumSegmentDuration = TimeSpan.FromSeconds(5)
            };
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(file, settings);
            HlsDeferredVodPlan sparse = Assert.IsType<HlsDeferredVodPlan>(session.Plan);
            Assert.All(sparse.Windows, window => Assert.True(window.Duration.Value <=
                5L * window.Duration.TimeBase.Denominator / window.Duration.TimeBase.Numerator));
            HlsSegmentSizeCheck check = await sparse.CheckSegmentSizesAsync();
            Assert.Equal(1, check.VerifiedSegments);
            Assert.Equal(0, check.OpenedWindows);
            Assert.Equal(session.SegmentCount - 1, check.EstimatedSegments);
            foreach (int index in new[] { 2, 0, session.SegmentCount - 1, 2 })
            {
                HlsMediaSegment result = await session.WriteSegmentAsync(index, Stream.Null);
                Assert.Equal(index, result.Number);
                Assert.InRange(result.ByteLength, 1, settings.MaximumSegmentBytes.Value);
            }
            Assert.Equal(3, sparse.CalculateBandwidth().MeasuredSegments);
        }

        [Fact]
        public async Task BothSchedulesMeasureActualTransportRatesAcrossOutOfOrderWritesAndRetries()
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await VideoAsync(allocator, largeCluster: 12));
            await using IContainerCueIndex index = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0);
            await using MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator);
            HlsDeferredVodPlan deferred = await HlsVodPlanner.CreateDeferredAsync(index, allocator);
            HlsVodPlan full = await HlsVodPlanner.CreateAsync(reader, allocator);
            foreach (HlsVodSchedule plan in new HlsVodSchedule[] { full, deferred })
            {
                source.Reads.Clear();
                HlsVodBandwidth estimated = plan.CalculateBandwidth();
                Assert.False(estimated.IsExact);
                Assert.True(estimated.Peak > estimated.Average);
                Assert.Empty(source.Reads);
                string master = await plan.CreateMasterPlaylistAsync("media.m3u8");
                estimated = plan.CalculateBandwidth();
                Assert.Contains($"BANDWIDTH={estimated.Peak},AVERAGE-BANDWIDTH={estimated.Average}", master);
                long[] lengths = new long[plan.SegmentCount];
                foreach (int number in new[] { 2, 2, 0, 3, 1 })
                {
                    using MemoryStream bytes = new();
                    await plan.WriteSegmentAsync(number, bytes);
                    lengths[number] = bytes.Length;
                    Assert.Equal(lengths.Count(size => size != 0), plan.CalculateBandwidth().MeasuredSegments);
                }
                source.Reads.Clear();
                HlsVodBandwidth actual = await plan.EstimateBandwidthAsync();
                Assert.True(actual.IsExact);
                Assert.Equal((lengths.Max() * 8 + 5) / 6, actual.Peak);
                Assert.Equal((lengths.Sum() * 8 + 23) / 24, actual.Average);
                Assert.True((await plan.CheckSegmentSizesAsync(lengths.Max())).GuaranteesFit);
                HlsSegmentSizeCheck excess = await plan.CheckSegmentSizesAsync(lengths.Max() - 1);
                Assert.Equal(HlsSegmentSizeStatus.MeasuredExcess, excess.Status);
                Assert.Equal(2, excess.SegmentNumber);
                Assert.Contains($"BANDWIDTH={actual.Peak},AVERAGE-BANDWIDTH={actual.Average}",
                    await plan.CreateMasterPlaylistAsync("media.m3u8"));
                Assert.Empty(source.Reads);
            }
        }

        [Fact]
        public async Task SeekHeadSkipsMiddleClustersAndOnlyRequestedCuesAreMaterialized()
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            byte[] video = await VideoAsync(allocator);
            await using TrackingRandomAccessSource source = new(video);
            await using (IContainerCueIndex index = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0))
            {
                Assert.Equal(24, index.Count);
                HlsDeferredVodPlan plan = await HlsVodPlanner.CreateDeferredAsync(index, allocator);
                Assert.Equal(4, plan.Windows.Count);
                Assert.Contains("#EXT-X-TARGETDURATION:6", plan.CreateMediaPlaylist(i => $"{i}.ts"));
                Assert.DoesNotContain(source.Reads, read => read.Offset > video.Length / 4 && read.Offset < video.Length * 3 / 4);
                Assert.Contains("BANDWIDTH=500000", await plan.CreateMasterPlaylistAsync("media.m3u8", 500000));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => plan.EstimateSizeAsync(1, new(true)).AsTask());
                byte[]? last = null;
                foreach (int number in new[] { 3, 0, 2, 3 })
                {
                    HlsCueSizeEstimate projection = plan.EstimateSizeFromCues(number);
                    MpegTsSizeEstimate estimate = await plan.EstimateSizeAsync(number);
                    Assert.True(projection.EstimatedMaximumBytes >= estimate.MaximumBytes);
                    source.Reads.Clear();
                    using MemoryStream stream = new();
                    HlsMediaSegment segment = await plan.WriteSegmentAsync(number, stream);
                    Assert.Equal(number, segment.Number);
                    Assert.InRange(stream.Length, 188, estimate.MaximumBytes!.Value);
                    Assert.True(source.Reads.Sum(item => item.Length) < video.Length / 2);
                    if (number == 3)
                    {
                        Assert.DoesNotContain(source.Reads, read => read.Offset < video.Length / 2);
                        if (last is not null) { Assert.Equal(last, stream.ToArray()); }
                        last = stream.ToArray();
                    }
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }

        [Fact]
        public async Task InconsistentCueCannotProducePartialTransportOutput()
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using ReadOnlyMemoryByteSource source = new(await VideoAsync(allocator, badCut: true));
            await using (IContainerCueIndex index = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0))
            {
                HlsDeferredVodPlan plan = await HlsVodPlanner.CreateDeferredAsync(index, allocator);
                using MemoryStream stream = new();
                HlsSegmentSizeCheck check = await plan.CheckSegmentSizesAsync(long.MaxValue, verifyAll: true);
                Assert.Equal(HlsSegmentSizeStatus.InvalidSegment, check.Status);
                Assert.Equal(0, check.SegmentNumber);
                Assert.NotEmpty(check.Reason!);
                await Assert.ThrowsAsync<InvalidDataException>(() => plan.WriteSegmentAsync(1, stream).AsTask());
                Assert.Equal(0, stream.Length);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task CueScreeningFindsTheLargestIntervalWithoutReadingAnyPacketsOrBypassingLimits()
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await VideoAsync(allocator, largeCluster: 12));
            await using IContainerCueIndex index = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0);
            HlsDeferredVodPlan plan = await HlsVodPlanner.CreateDeferredAsync(index, allocator, new()
            {
                Transport = new() { MaximumOutputBytes = 188 }
            });
            source.Reads.Clear();
            HlsCueSizeEstimate[] estimates = plan.EstimateSizesFromCues().ToArray();
            Assert.Equal(plan.Windows.Count, estimates.Length);
            HlsCueSizeEstimate largest = plan.EstimateSizeFromCues(2);
            Assert.Equal(estimates[2], largest);
            long maximum = largest.EstimatedMaximumBytes!.Value;
            Assert.Equal(maximum, plan.EstimateMaximumSizeFromCues());
            Assert.Equal(0, maximum % 188);
            Assert.False(largest.MayExceed(maximum));
            Assert.Equal(largest, Assert.Single(estimates, item => item.MayExceed(maximum - 1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => largest.MayExceed(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => plan.EstimateSizeFromCues(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => plan.EstimateSizeFromCues(plan.Windows.Count));
            Assert.ThrowsAny<OperationCanceledException>(() => plan.EstimateMaximumSizeFromCues(new(true)));
            Assert.Empty(source.Reads);
            HlsSegmentSizeCheck configured = await plan.CheckSegmentSizesAsync(long.MaxValue);
            Assert.Equal(188, configured.MaximumBytes);
            Assert.Equal(HlsSegmentSizeStatus.BoundExceedsLimit, configured.Status);
            Assert.Equal(0, configured.SegmentNumber);
            HlsDeferredVodPlan unrestricted = await HlsVodPlanner.CreateDeferredAsync(index, allocator);
            long threshold = estimates.Where(item => item.Number != 2).Max(item => item.EstimatedMaximumBytes!.Value);
            HlsSegmentSizeCheck problem = await unrestricted.CheckSegmentSizesAsync(threshold);
            Assert.Equal(HlsSegmentSizeStatus.BoundExceedsLimit, problem.Status);
            Assert.Equal(2, problem.SegmentNumber);
            Assert.Equal(2, problem.OpenedWindows);
            Assert.Equal(1, problem.EstimatedSegments);
            Assert.True(problem.SegmentBytes > threshold);
            Assert.NotEmpty(problem.Reason!);
            source.Reads.Clear();
            HlsSegmentSizeCheck probable = await unrestricted.CheckSegmentSizesAsync(maximum);
            Assert.Equal(HlsSegmentSizeStatus.Estimated, probable.Status);
            Assert.False(probable.GuaranteesFit);
            Assert.Equal(2, probable.VerifiedSegments);
            Assert.Equal(2, probable.EstimatedSegments);
            Assert.Empty(source.Reads);
            HlsSegmentSizeCheck verified = await unrestricted.CheckSegmentSizesAsync(maximum, verifyAll: true);
            Assert.True(verified.GuaranteesFit);
            Assert.Equal(2, verified.OpenedWindows);
            HlsMediaSegment written = await unrestricted.WriteSegmentAsync(2, Stream.Null);
            Assert.InRange(written.ByteLength, 65536, maximum);
            using MemoryStream destination = new();
            await Assert.ThrowsAsync<NotSupportedException>(() => plan.WriteSegmentAsync(2, destination).AsTask());
            Assert.Equal(0, destination.Length);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task MissingVideoCadenceFlagsEveryIntervalForPacketInspection(bool finalDuration)
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await VideoAsync(allocator, declareDuration: false,
                finalDuration: finalDuration));
            await using IContainerCueIndex index = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0);
            HlsDeferredVodPlan plan = await HlsVodPlanner.CreateDeferredAsync(index, allocator);
            source.Reads.Clear();
            Assert.Null(plan.EstimateMaximumSizeFromCues());
            Assert.All(plan.EstimateSizesFromCues(), estimate =>
            {
                Assert.True(estimate.SourceWindowBytes > 0);
                Assert.Null(estimate.EstimatedMaximumBytes);
                Assert.True(estimate.MayExceed(long.MaxValue));
            });
            Assert.Empty(source.Reads);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                plan.CheckSegmentSizesAsync(long.MaxValue, cancellationToken: new(true)).AsTask());
            HlsSegmentSizeCheck limited = await plan.CheckSegmentSizesAsync(long.MaxValue, maximumPacketWindows: 1);
            Assert.Equal(HlsSegmentSizeStatus.InspectionLimitReached, limited.Status);
            Assert.Equal(1, limited.SegmentNumber);
            HlsSegmentSizeCheck all = await plan.CheckSegmentSizesAsync(long.MaxValue);
            Assert.Equal(plan.SegmentCount - 1, all.OpenedWindows);
            if (finalDuration)
            {
                Assert.True(all.GuaranteesFit, all.Reason);
                Assert.False(plan.CalculateBandwidth().IsExact);
            }
            else
            {
                Assert.Equal(HlsSegmentSizeStatus.InvalidSegment, all.Status);
                Assert.Equal(plan.SegmentCount - 1, all.SegmentNumber);
                Assert.NotEmpty(all.Reason!);
            }
        }

        [Fact]
        public async Task DeferredAacMatchesIndexedWritesAcrossEmptyWindowsAndDependentMp3Restart()
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            byte[] audio = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp3", "crc-48000-2.mp3"));
            await using ReadOnlyMemoryByteSource source = new(await VideoAsync(allocator, sparseMp3: audio));
            MediaEngine engine = new MediaEngineBuilder().AddAudioDecoder(new Mp3DecoderFactory()).Build();
            HlsVodOptions options = new() { AudioStreamIndex = 1, AacPreparation = new(engine) };
            await using (IContainerCueIndex index = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0))
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                HlsDeferredVodPlan deferred = await HlsVodPlanner.CreateDeferredAsync(index, allocator, options);
                HlsVodPlan full = await HlsVodPlanner.CreateAsync(reader, allocator, options);
                Assert.True(full.CopiesVideo);
                Assert.False(full.CopiesAudio);
                Assert.Equal(full.AudioEncoding!.Presentation, deferred.AudioEncoding!.Presentation);
                foreach (int number in new[] { 2, 3, 1, 0 })
                {
                    using MemoryStream expected = new();
                    using MemoryStream actual = new();
                    await full.WriteSegmentAsync(number, expected);
                    await deferred.WriteSegmentAsync(number, actual);
                    Assert.Equal(expected.ToArray(), actual.ToArray());
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static byte[] Mp3Burst(byte[] audio, int first, int count, int offset = 0)
        {
            const int frameBytes = 384;
            const int frameMilliseconds = 24;
            return Enumerable.Range(0, count).SelectMany(i => Block(track: 2, timestamp: (short)(offset + i * frameMilliseconds),
                payload: audio.AsSpan((first + i) * frameBytes, frameBytes).ToArray())).ToArray();
        }

        private static async Task<byte[]> VideoAsync(MediaBufferAllocator allocator, bool badCut = false,
            ulong? largeCluster = null, bool declareDuration = true, bool finalDuration = false, byte[]? sparseMp3 = null)
        {
            await using ReadOnlyMemoryByteSource source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            await using Mp4Reader mp4 = await Mp4Reader.OpenAsync(source, allocator);
            using MediaPacket idr = await mp4.ReadPacketAtAsync(0, 0);
            byte[] info = Field(0x1549A966, [.. InfoFields, .. Float(0x4489, 24000)]);
            byte[] track = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 17), .. Unsigned(0x83, 1),
                .. Field(0x86, "V_MPEG4/ISO/AVC"u8), .. Field(0x63A2, mp4.Streams[0].Configuration.Span),
                .. declareDuration ? Unsigned(0x23E383, 1000000000) : Array.Empty<byte>(),
                .. Field(0xE0, [.. Unsigned(0xB0, 64), .. Unsigned(0xBA, 48)])]);
            if (sparseMp3 is not null) { track = [.. track, .. MpegTrack(2, "A_MPEG/L3"u8, 48000, 2)]; }
            List<byte[]> parts = [SeekHead(0), info, Field(0x1654AE6B, track)];
            ulong offset = (ulong)parts.Sum(part => part.Length);
            List<byte> cues = [];
            for (ulong i = 0; i < 24; i++)
            {
                ulong ticks = i * 1000;
                ulong time = badCut && i == 6 ? ticks + 1 : ticks;
                cues.AddRange(Field(0xBB, [.. Unsigned(0xB3, time),
                    .. Field(0xB7, [.. Unsigned(0xF7, 1), .. Unsigned(0xF1, offset),
                        .. Unsigned(0xF0, (ulong)Unsigned(0xE7, ticks).Length)])]));
                byte[] picture = idr.Data.ToArray();
                if (i == largeCluster)
                {
                    // One 64 KiB length-prefixed AVC filler NAL in the selected picture.
                    picture = [.. picture, 0, 1, 0, 0, 0x0C, .. Enumerable.Repeat((byte)0xFF, 65534), 0x80];
                }
                byte[] block = finalDuration && i == 23
                    ? Field(0xA0, [.. Block(0xA1, flags: 0, payload: picture), .. Unsigned(0x9B, 1000)])
                    : Block(payload: picture);
                byte[] sound = sparseMp3 is null ? [] : i switch
                {
                    2 => Mp3Burst(sparseMp3, 0, 16),
                    9 => Mp3Burst(sparseMp3, 16, 4, 16 * 24 - 7000),
                    16 => Mp3Burst(sparseMp3, 20, 20),
                    _ => []
                };
                byte[] cluster = Cluster(Unsigned(0xE7, ticks), block, sound, Field(0xEC, new byte[2048]));
                parts.Add(cluster);
                offset += (ulong)cluster.Length;
            }
            parts[0] = SeekHead(offset);
            parts.Add(Field(0x1C53BB6B, cues.ToArray()));
            return Document(parts.ToArray());
        }

        private static byte[] SeekHead(ulong offset) => Field(0x114D9B74, Field(0x4DBB,
            [.. Field(0x53AB, [0x1C, 0x53, 0xBB, 0x6B]), .. Unsigned(0x53AC, offset)]));
    }
}
