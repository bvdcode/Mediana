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
        public async Task SeekHeadSkipsMiddleClustersAndOnlyRequestedCuesAreMaterialized()
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            byte[] video = await VideoAsync(allocator);
            await using TrackingRandomAccessSource source = new(video);
            await using (IContainerCueIndex index = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0))
            {
                Assert.Equal(24, index.Count);
                HlsDeferredVodPlan plan = HlsVodPlanner.CreateDeferred(index, allocator);
                Assert.Equal(4, plan.Windows.Count);
                Assert.Contains("#EXT-X-TARGETDURATION:6", plan.CreateMediaPlaylist(i => $"{i}.ts"));
                Assert.DoesNotContain(source.Reads, read => read.Offset > video.Length / 4 && read.Offset < video.Length * 3 / 4);
                Assert.Contains("BANDWIDTH=500000", await plan.CreateMasterPlaylistAsync("media.m3u8", 500000));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => plan.EstimateSizeAsync(1, new(true)).AsTask());
                byte[]? last = null;
                foreach (int number in new[] { 3, 0, 2, 3 })
                {
                    MpegTsSizeEstimate estimate = await plan.EstimateSizeAsync(number);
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
                HlsDeferredVodPlan plan = HlsVodPlanner.CreateDeferred(index, allocator);
                using MemoryStream stream = new();
                await Assert.ThrowsAsync<InvalidDataException>(() => plan.WriteSegmentAsync(1, stream).AsTask());
                Assert.Equal(0, stream.Length);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task<byte[]> VideoAsync(MediaBufferAllocator allocator, bool badCut = false)
        {
            await using ReadOnlyMemoryByteSource source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            await using Mp4Reader mp4 = await Mp4Reader.OpenAsync(source, allocator);
            using MediaPacket idr = await mp4.ReadPacketAtAsync(0, 0);
            byte[] info = Field(0x1549A966, [.. InfoFields, .. Float(0x4489, 24000)]);
            byte[] track = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 17), .. Unsigned(0x83, 1),
                .. Field(0x86, "V_MPEG4/ISO/AVC"u8), .. Field(0x63A2, mp4.Streams[0].Configuration.Span),
                .. Unsigned(0x23E383, 1000000000), .. Field(0xE0, [.. Unsigned(0xB0, 64), .. Unsigned(0xBA, 48)])]);
            List<byte[]> parts = [SeekHead(0), info, Field(0x1654AE6B, track)];
            ulong offset = (ulong)parts.Sum(part => part.Length);
            List<byte> cues = [];
            for (ulong i = 0; i < 24; i++)
            {
                ulong ticks = i * 1000;
                ulong time = badCut && i == 6 ? ticks + 1 : ticks;
                cues.AddRange(Field(0xBB, [.. Unsigned(0xB3, time),
                    .. Field(0xB7, [.. Unsigned(0xF7, 1), .. Unsigned(0xF1, offset)])]));
                byte[] cluster = Cluster(Unsigned(0xE7, ticks), Block(payload: idr.Data.ToArray()), Field(0xEC, new byte[2048]));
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
