// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaSeekIndexTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        public async Task SparseOrMissingCuesKeepVideoWindowsOnTheSegmentTimeline(int stride)
        {
            byte[] data = Video(stride);
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(data, 7);
            await using (IContainerSeekIndex directory = await MatroskaReader.OpenSeekIndexAsync(source, allocator))
            {
                Assert.Null(directory.Info.StreamInfo![0].PacketIndex);
                Assert.Equal(MediaKind.Video, directory.Streams[0].Kind);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    directory.OpenVideoWindowAsync(0, Window(2), new(true)).AsTask());
                foreach (int time in new[] { 17, 4, 0, 22, 17 })
                {
                    source.Reads.Clear();
                    await using IIndexedPacketTimingReader reader = await directory.OpenVideoWindowAsync(0, Window(time));
                    long count = reader.GetPacketCount(0);
                    Assert.InRange(count, 1, 7);
                    ContainerSeekPoint point = Assert.IsType<ContainerSeekPoint>(reader.FindSeekPoint(0, Window(time).Start, count));
                    Assert.Equal(Window(time).Start, point.PresentationTime);
                    using MediaPacket packet = await reader.ReadPacketAtAsync(0, point.PacketIndex);
                    Assert.Equal(time, packet.Data.Span[0]);
                    Assert.True(source.Reads.Sum(item => item.Length) < data.Length / 2);
                }
                await using IIndexedPacketTimingReader full = await directory.OpenFullAsync();
                Assert.Equal(24, full.GetPacketCount(0));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }

        [Fact]
        public async Task ReadAheadSharesHeaderReadsAndKeepsTheSequentialPositionSeparate()
        {
            byte[] bytes = Video(1);
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(bytes);
            await using (ReadAheadByteSource buffered = new(source, allocator, bytes.Length))
            {
                await using IContainerSeekIndex directory = await MatroskaReader.OpenSeekIndexAsync(buffered, allocator);
                await using IIndexedPacketTimingReader window = await directory.OpenVideoWindowAsync(0, Window(10));
                using MediaPacket packet = await window.ReadPacketAtAsync(0, 0);
                byte[] prefix = new byte[24];
                Assert.Equal(prefix.Length, await buffered.ReadAsync(prefix));
                Assert.Equal(bytes[..prefix.Length], prefix);
                Assert.Single(source.Reads);
            }
            Assert.False(source.IsDisposed);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task InterleavedPacketReadsReuseIndependentWindowsUntilEviction()
        {
            byte[] bytes = Video(1);
            MediaBufferAllocator allocator = new(128);
            await using TrackingRandomAccessSource source = new(bytes);
            await using (ReadAheadByteSource buffered = new(source, allocator, windowBytes: 64, windowCount: 2))
            {
                byte[] payload = new byte[8];
                foreach (int offset in new[] { 23, 89, 0, 64, 24, 96, 128, 66, 16 })
                {
                    Assert.Equal(payload.Length, await buffered.ReadAtAsync(offset, payload));
                    Assert.Equal(bytes[offset..(offset + payload.Length)], payload);
                }
                Assert.Equal(new long[] { 0, 64, 128, 0 }, source.Reads.Select(range => range.Offset));
                Assert.Equal(128, allocator.AllocatedBytes);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ShortRangeReadsNeverExposeUnwrittenBytesAfterAnUnalignedSeek()
        {
            byte[] bytes = Video(1);
            await using TrackingRandomAccessSource source = new(bytes, maxRead: 3);
            await using ReadAheadByteSource buffered = new(source, new(128), windowBytes: 64, windowCount: 2);
            byte[] payload = new byte[12];
            foreach (int offset in new[] { 51, 59, 64, 173, 54, 1, bytes.Length - 1, bytes.Length })
            {
                int count = await buffered.ReadAtAsync(offset, payload);
                Assert.InRange(count, offset == bytes.Length ? 0 : 1, Math.Min(3, bytes.Length - offset));
                Assert.Equal(bytes[offset..(offset + count)], payload[..count]);
            }
        }

        private static MediaTimeRange Window(int second) =>
            new(new(second, new(1, 1)), new(second + 1, new(1, 1)));

        private static byte[] Video(int stride)
        {
            byte[] info = Field(0x1549A966, InfoFields);
            byte[] track = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 17), .. Unsigned(0x83, 1),
                .. Field(0x86, "V_MJPEG"u8), .. Unsigned(0x23E383, 1000000000),
                .. Field(0xE0, [.. Unsigned(0xB0, 16), .. Unsigned(0xBA, 16)])]);
            byte[] tracks = Field(0x1654AE6B, track);
            List<byte[]> parts = [info, tracks];
            List<byte> cues = [];
            ulong offset = (ulong)(info.Length + tracks.Length);
            for (byte i = 0; i < 24; i++)
            {
                ulong ticks = i * 1000UL;
                if (stride > 0 && i % stride == 0)
                {
                    cues.AddRange(Field(0xBB, [.. Unsigned(0xB3, ticks),
                        .. Field(0xB7, [.. Unsigned(0xF7, 1), .. Unsigned(0xF1, offset)])]));
                }
                byte[] cluster = Cluster(Unsigned(0xE7, ticks), Block(payload: [i, .. new byte[256]]));
                parts.Add(cluster);
                offset += (ulong)cluster.Length;
            }
            if (stride > 0) { parts.Add(Field(0x1C53BB6B, cues.ToArray())); }
            return Document(parts.ToArray());
        }
    }
}
