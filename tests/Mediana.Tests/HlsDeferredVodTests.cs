// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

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
            HlsDeferredVodPlan unrestricted = await HlsVodPlanner.CreateDeferredAsync(index, allocator);
            HlsMediaSegment written = await unrestricted.WriteSegmentAsync(2, Stream.Null);
            Assert.InRange(written.ByteLength, 65536, maximum);
            using MemoryStream destination = new();
            await Assert.ThrowsAsync<NotSupportedException>(() => plan.WriteSegmentAsync(2, destination).AsTask());
            Assert.Equal(0, destination.Length);
        }

        [Fact]
        public async Task MissingVideoCadenceFlagsEveryIntervalForPacketInspection()
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await VideoAsync(allocator, declareDuration: false));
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
        }

        private static async Task<byte[]> VideoAsync(MediaBufferAllocator allocator, bool badCut = false,
            ulong? largeCluster = null, bool declareDuration = true)
        {
            await using ReadOnlyMemoryByteSource source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            await using Mp4Reader mp4 = await Mp4Reader.OpenAsync(source, allocator);
            using MediaPacket idr = await mp4.ReadPacketAtAsync(0, 0);
            byte[] info = Field(0x1549A966, [.. InfoFields, .. Float(0x4489, 24000)]);
            byte[] track = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 17), .. Unsigned(0x83, 1),
                .. Field(0x86, "V_MPEG4/ISO/AVC"u8), .. Field(0x63A2, mp4.Streams[0].Configuration.Span),
                .. declareDuration ? Unsigned(0x23E383, 1000000000) : Array.Empty<byte>(),
                .. Field(0xE0, [.. Unsigned(0xB0, 64), .. Unsigned(0xBA, 48)])]);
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
                byte[] cluster = Cluster(Unsigned(0xE7, ticks), Block(payload: picture), Field(0xEC, new byte[2048]));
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
