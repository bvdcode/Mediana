// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class IndexedPacketRangeTests
    {
        [Theory]
        [InlineData("movie-two-audio.mkv")]
        [InlineData("opus-mono.webm")]
        [InlineData("vorbis-mono.webm")]
        [InlineData("mp3-low-rate.mka")]
        [InlineData("aac-lace-ebml.mka")]
        [InlineData("aac-lace-group-ebml.mka")]
        [InlineData("aac-lace-fixed.mka")]
        [InlineData("aac-lace-xiph.mka")]
        public async Task MatroskaReadsOnlyRequestedPayloadBytes(string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", file));
            await using TrackingRandomAccessSource source = new(bytes);
            MediaBufferAllocator allocator = new(1048576);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                await VerifyIndexedReadsAsync(reader, source, allocator);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("avc-aac.mp4")]
        [InlineData("fragment-relative.mp4")]
        public async Task Mp4ReadsOnlyRequestedPayloadBytes(string file)
        {
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync(file));
            MediaBufferAllocator allocator = new(1048576);
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator))
            {
                await VerifyIndexedReadsAsync(reader, source, allocator);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task CancelledPartialReadLeavesTheIndexAndSequentialPositionIntact()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "aac-lace-ebml.mka"));
            await using TrackingRandomAccessSource source = new(bytes, maxRead: 3);
            MediaBufferAllocator allocator = new(1048576);
            await using MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator);
            using CancellationTokenSource cancellation = new();
            source.Reads.Clear();
            source.AfterRead = cancellation.Cancel;
            byte[] buffer = new byte[9];
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await reader.ReadPacketRangeAtAsync(0, 1, 4, buffer, cancellation.Token));
            (long start, int length) = Assert.Single(source.Reads);
            Assert.Equal(3, length);

            source.AfterRead = null;
            source.Reads.Clear();
            Assert.Equal(235, await reader.GetPacketSizeAsync(0, 1));
            Assert.Empty(source.Reads);
            Assert.Equal(9, await reader.ReadPacketRangeAtAsync(0, 1, 4, buffer));
            Assert.Equal(new[] { (start, 3), (start + 3, 3), (start + 6, 3) }, source.Reads);
            using MediaPacket? first = await reader.ReadPacketAsync();
            using MediaPacket? second = await reader.ReadPacketAsync();
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal(192, first.Data.Length);
            Assert.True(second.Data.Span.Slice(4, buffer.Length).SequenceEqual(buffer));
        }

        private static async Task VerifyIndexedReadsAsync(IIndexedPacketRangeReader reader, TrackingRandomAccessSource source,
            MediaBufferAllocator allocator)
        {
            long retained = allocator.AllocatedBytes;
            byte[] buffer = new byte[11];
            source.Reads.Clear();
            foreach (EncodedStreamInfo stream in reader.Streams)
            {
                int track = stream.StreamIndex;
                long count = reader.GetPacketCount(track);
                Assert.True(count > 0);
                for (long packet = count - 1; packet >= 0; packet--)
                {
                    int? size = await reader.GetPacketSizeAsync(track, packet);
                    Assert.Empty(source.Reads);
                    using MediaPacket full = await reader.ReadPacketAtAsync(track, packet);
                    Assert.Equal(full.Data.Length, size);
                    (long start, int length) = Assert.Single(source.Reads);
                    Assert.Equal(full.Data.Length, length);
                    source.Reads.Clear();

                    int offset = length / 2;
                    int expected = Math.Min(buffer.Length, length - offset);
                    Assert.Equal(expected, await reader.ReadPacketRangeAtAsync(track, packet, offset, buffer));
                    Assert.Equal((start + offset, expected), Assert.Single(source.Reads));
                    Assert.True(full.Data.Span.Slice(offset, expected).SequenceEqual(buffer.AsSpan(0, expected)));
                    source.Reads.Clear();
                    int prefix = await reader.ReadPacketPrefixAtAsync(track, packet, buffer);
                    Assert.Equal(Math.Min(buffer.Length, length), prefix);
                    Assert.Equal((start, prefix), Assert.Single(source.Reads));
                    Assert.True(full.Data.Span[..prefix].SequenceEqual(buffer.AsSpan(0, prefix)));
                    source.Reads.Clear();
                    Assert.Equal(0, await reader.ReadPacketRangeAtAsync(track, packet, length, buffer));
                    Assert.Equal(0, await reader.ReadPacketRangeAtAsync(track, packet, 0, Memory<byte>.Empty));
                    Assert.Empty(source.Reads);
                }
                Assert.Equal(retained, allocator.AllocatedBytes);
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await reader.GetPacketSizeAsync(track, count));
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await reader.ReadPacketRangeAtAsync(track, 0, -1, buffer));
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await reader.ReadPacketRangeAtAsync(track, 0, int.MaxValue, buffer));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await reader.GetPacketSizeAsync(track, 0, new CancellationToken(true)));
                Assert.Empty(source.Reads);
            }
            using MediaPacket? next = await reader.ReadPacketAsync();
            Assert.NotNull(next);
            using MediaPacket first = await reader.ReadPacketAtAsync(next.StreamIndex, 0);
            Assert.True(first.Data.Span.SequenceEqual(next.Data.Span));
        }
    }
}
