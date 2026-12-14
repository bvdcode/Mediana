// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Execution;

namespace Mediana.Containers.Avi.Tests
{
    public class AviPacketRangeTests
    {
        [Theory]
        [InlineData("h264-avcc.avi")]
        [InlineData("h264-annexb.avi")]
        [InlineData("h264-5472x3648.avi")]
        public async Task RangedInspectionMatchesFullAccessUnits(string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", file));
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using AviTestSource source = new(bytes);
            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            H264RandomAccessInspector inspector = new(reader.Streams[0]);
            for (long packet = 0; packet < reader.GetPacketCount(0); packet++)
            {
                using MediaPacket unit = await reader.ReadPacketAtAsync(0, packet);
                RandomAccessInspection actual = await IndexedRandomAccessInspection.InspectAsync(reader, 0, packet, inspector, allocator);
                Assert.NotEqual(RandomAccessInspection.Inconclusive, actual);
                Assert.Equal(inspector.IsIdr(unit), actual == RandomAccessInspection.Independent);
            }
        }

        [Theory]
        [InlineData("h264-avcc.avi")]
        [InlineData("h264-annexb.avi")]
        public async Task ProbesFirstMovieChunkOnlyOnceAfterReadingTheOldIndex(string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", file));
            long firstChunk = bytes.AsSpan().IndexOf("movi"u8) + 4;
            int index = bytes.AsSpan().LastIndexOf("idx1"u8);
            Assert.True(firstChunk > 3 && index > firstChunk);
            List<long> offsets = [];
            await using AviTestSource source = new(bytes, onOffset: offsets.Add);
            await using AviReader reader = await AviReader.OpenAsync(source, new MediaBufferAllocator(1024 * 1024));
            Assert.Single(offsets.SkipWhile(offset => offset < index), offset => offset == firstChunk);
        }

        [Fact]
        public async Task LargeAvcPictureUsesOnlyItsOpeningHeader()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "h264-5472x3648.avi"));
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using AviTestSource source = new(bytes);
            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            Assert.True(source.ReadBytes < bytes.Length / 4);
            long before = source.ReadBytes;
            byte[] suffix = new byte[5];
            int size = Assert.IsType<int>(await reader.GetPacketSizeAsync(0, 0));
            Assert.Equal(5, await reader.ReadPacketRangeAtAsync(0, 0, size - 5, suffix));
            Assert.Equal(before + 5, source.ReadBytes);
            using MediaPacket picture = await reader.ReadPacketAtAsync(0, 0);
            Assert.True(picture.Data.Span[^5..].SequenceEqual(suffix));
        }

        [Theory]
        [InlineData("h264-avcc.avi")]
        [InlineData("h264-annexb.avi")]
        [InlineData("mjpeg-pcm.avi")]
        [InlineData("Mpeg4Visual/xvid.avi")]
        public async Task RangesMatchPacketsWithoutAdvancingTheReader(string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", file));
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using AviTestSource source = new(bytes, 37);
            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                IIndexedPacketRangeReader ranges = reader;
                byte[] buffer = new byte[23];
                foreach (EncodedStreamInfo stream in reader.Streams)
                {
                    int track = stream.StreamIndex;
                    for (long i = reader.GetPacketCount(track) - 1; i >= 0; i--)
                    {
                        using MediaPacket packet = await reader.ReadPacketAtAsync(track, i);
                        int length = packet.Data.Length;
                        long before = source.ReadBytes;
                        Assert.Equal(length, await ranges.GetPacketSizeAsync(track, i));
                        Assert.Equal(0, await ranges.ReadPacketRangeAtAsync(track, i, length, buffer));
                        Assert.Equal(0, await ranges.ReadPacketRangeAtAsync(track, i, 0, Memory<byte>.Empty));
                        Assert.Equal(before, source.ReadBytes);
                        int offset = Math.Max(0, length - 19);
                        int count = await ranges.ReadPacketRangeAtAsync(track, i, offset, buffer);
                        Assert.Equal(length - offset, count);
                        Assert.True(packet.Data.Span[offset..].SequenceEqual(buffer.AsSpan(0, count)));
                    }
                }
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
                    await ranges.ReadPacketRangeAtAsync(0, 0, -1, buffer));
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
                    await ranges.ReadPacketRangeAtAsync(0, 0, int.MaxValue, buffer));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                    await ranges.GetPacketSizeAsync(0, 0, new CancellationToken(true)));
                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                using MediaPacket indexed = await reader.ReadPacketAtAsync(first.StreamIndex, 0);
                Assert.True(first.Data.Span.SequenceEqual(indexed.Data.Span));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
