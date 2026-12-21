// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana.Containers.Avi.Tests
{
    public class AviPacketRangeTests
    {
        [Theory]
        [InlineData("h264-annexb.avi")]
        [InlineData("h264-avcc.avi")]
        public async Task UnmovedPicturesKeepTheirDisplayTimeWhenBFramesShiftTheDecodeClock(string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", file));
            int header = bytes.AsSpan().IndexOf("strh"u8);
            const int start = 7;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(header + 8 + 28), start);
            await using AviTestSource source = new(bytes);
            await using AviReader reader = await AviReader.OpenAsync(source, new MediaBufferAllocator(1024 * 1024));
            TimeBase clock = new(1, 12);
            int[] presentation =
            [
                0, 3, 1, 2, 6, 4, 5, 9, 7, 8, 11, 10,
                12, 14, 13, 17, 15, 16, 19, 18, 22, 20, 21, 23,
                24, 27, 25, 26, 30, 28, 29, 33, 31, 32, 35, 34,
                36, 38, 37, 41, 39, 40, 42, 43, 46, 44, 45, 47
            ];
            Assert.Equal(presentation.Length, reader.GetPacketCount(0));
            for (int i = 0; i < presentation.Length; i++)
            {
                ContainerPacketTiming timing = reader.GetPacketTiming(0, i);
                Assert.Equal(new MediaTimestamp(start + presentation[i], clock), timing.PresentationTime);
                Assert.Equal(new MediaTimestamp(start + i - 1, clock), timing.DecodeTime);
                Assert.Equal(new MediaDuration(1, clock), reader.GetPresentationDuration(0, i));
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, i);
                Assert.Equal(timing.PresentationTime, packet.PresentationTime);
                Assert.Equal(timing.DecodeTime, packet.DecodeTime);
            }
        }

        [Fact]
        public async Task ReorderedVideoIndexFitsOneSixteenKiBPoolPage()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "h264-avcc.avi"));
            MediaBufferAllocator allocator = MediaBufferAllocator.FromArrayPool(24 * 1024, ArrayPool<byte>.Shared);
            await using AviTestSource source = new(bytes);
            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                Assert.Equal(48, reader.GetPacketCount(0));
                Assert.InRange(allocator.AllocatedBytes, 1, 20 * 1024);
                Assert.NotNull(reader.GetPacketTiming(0, 47).PresentationTime);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("h264-avcc.avi")]
        [InlineData("h264-annexb.avi")]
        public async Task SparseAvcProbesAvoidFillingReadAheadWindows(string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", file));
            MediaBufferAllocator allocator = new(1024 * 1024);
            int index = bytes.AsSpan().LastIndexOf("idx1"u8) + 8;
            int relativeOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(index + 16 + 8));
            int secondChunk = bytes.AsSpan().IndexOf("movi"u8) + relativeOffset;
            int prefix = 0;
            await using AviTestSource input = new(bytes, onRange: (offset, count) =>
            {
                if (offset == secondChunk)
                {
                    prefix += count;
                }
            });
            await using ReadAheadByteSource cached = new(input, allocator, windowBytes: 64);
            await using RandomAccessCursorByteSource replay = new(cached, leaveOpen: true);
            AviReaderFactory factory = new(new() { CoalesceAvcHeaders = false });
            await using IContainerReader container = await factory.OpenAsync(replay, allocator);
            AviReader reader = Assert.IsType<AviReader>(container);
            Assert.Equal(48, reader.GetPacketCount(0));
            Assert.InRange(prefix, 8, 8 + 24);
            long before = input.ReadBytes;
            using MediaPacket packet = await reader.ReadPacketAtAsync(0, 1);
            Assert.Equal(await reader.GetPacketSizeAsync(0, 1), packet.Data.Length);
            Assert.True(input.ReadBytes > before);
        }

        [Theory]
        [InlineData("h264-avcc.avi")]
        [InlineData("h264-annexb.avi")]
        public async Task SeparateAvcHeadersReduceTransferWithoutChangingTheIndex(string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", file));
            MediaBufferAllocator allocator = new(1024 * 1024);
            int groupedReads = 0;
            int separateReads = 0;
            await using AviTestSource grouped = new(bytes, onOffset: _ => groupedReads++);
            await using AviTestSource separate = new(bytes, onOffset: _ => separateReads++);
            await using AviReader expected = await AviReader.OpenAsync(grouped, allocator);
            AviReaderFactory factory = new(new() { CoalesceAvcHeaders = false });
            await using IContainerReader reader = await factory.OpenAsync(separate, allocator);
            AviReader actual = Assert.IsType<AviReader>(reader);
            Assert.True(separate.ReadBytes < grouped.ReadBytes);
            Assert.True(separateReads > groupedReads);
            Assert.Equal(expected.Streams[0].Format, actual.Streams[0].Format);
            Assert.Equal(expected.Streams[0].Configuration.Span, actual.Streams[0].Configuration.Span);
            Assert.Equal(expected.GetPacketCount(0), actual.GetPacketCount(0));
            long before = separate.ReadBytes;
            for (long packet = 0; packet < expected.GetPacketCount(0); packet++)
            {
                Assert.Equal(expected.GetPacketTiming(0, packet), actual.GetPacketTiming(0, packet));
                Assert.Equal(await expected.GetPacketSizeAsync(0, packet), await actual.GetPacketSizeAsync(0, packet));
            }
            Assert.Equal(before, separate.ReadBytes);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task AvcHeadersMustStillMatchTheIndex(bool coalesce)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "h264-annexb.avi"));
            int index = bytes.AsSpan().LastIndexOf("idx1"u8) + 8;
            int offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(index + 5 * 16 + 8));
            int chunk = bytes.AsSpan().IndexOf("movi"u8) + offset;
            Assert.True(bytes.AsSpan(chunk).StartsWith("00dc"u8));
            bytes[chunk + 4] ^= 1;
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using AviTestSource source = new(bytes);
            AviReaderFactory factory = new(new() { CoalesceAvcHeaders = coalesce });
            await Assert.ThrowsAsync<InvalidDataException>(async () => await factory.OpenAsync(source, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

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
