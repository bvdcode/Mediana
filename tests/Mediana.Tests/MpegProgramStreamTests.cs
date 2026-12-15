// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.IO;

namespace Mediana.Tests
{
    public class MpegProgramStreamTests
    {
        private static MpegPsReaderFactory Progressive { get; } = new(MpegSystemsReadMode.Progressive);

        [Theory]
        [InlineData(1)]
        [InlineData(12)]
        [InlineData(14)]
        [InlineData(4096)]
        public async Task StuffedPackAndProgramEndCanStraddleReads(int step)
        {
            byte[] pack = [0, 0, 1, 0xba, 0x44, 0, 4, 0, 4, 1, 0, 0, 3, 0xfb, 0xff, 0xff, 0xff];
            byte[] pes = [0, 0, 1, 0xe0, 0, 4, 0x80, 0, 0, 42];
            await using ShortReadSource source = new([.. pack, .. pes, 0, 0, 1, 0xb9], step);
            await using IContainerReader reader = await Progressive.OpenAsync(source, new(1 << 20));
            using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            Assert.Equal(42, Assert.Single(packet.Data.ToArray()));
            Assert.Null(await reader.ReadPacketAsync());
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(12)]
        [InlineData(14)]
        [InlineData(16)]
        public async Task DeclaredEndInsidePackFailsEvenAtAWindowBoundary(int length)
        {
            byte[] pack = [0, 0, 1, 0xba, 0x44, 0, 4, 0, 4, 1, 0, 0, 3, 0xfb, 0xff, 0xff, 0xff];
            byte[] pes = new byte[4096];
            ((ReadOnlySpan<byte>)[0, 0, 1, 0xe0, 0x0f, 0xfa, 0x80, 0, 0]).CopyTo(pes);
            byte[] program = [.. pes, .. pack[..length]];
            await using ReadOnlyMemoryByteSource source = new(program);
            MediaBufferAllocator allocator = new(1 << 20);
            await Assert.ThrowsAsync<InvalidDataException>(() => Progressive.OpenAsync(source, allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("Mpeg1Video", "ipb.mpg", "mpeg1video", 1)]
        [InlineData("ReadSupport", "mixed.mpg", "mpeg2video", 71)]
        public async Task FirstPacketsSurviveWindowChangesAndReaderDisposal(string folder, string file, string codec, int step)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", folder, file));
            MediaBufferAllocator pool = new(1 << 20);
            await using ShortReadSource source = new(bytes, step);
            await using IContainerReader reader = await Progressive.OpenAsync(source, pool);
            Assert.InRange(source.Position, 1, bytes.Length / 2);
            Assert.Equal(codec, reader.Streams[0].CodecId);
            Assert.Equal(StreamFormats.Mp2ByteStream, reader.Streams[1].Format);
            Assert.All(reader.Info.StreamInfo!.Values, stream => Assert.Null(stream.PacketIndex));
            using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            Assert.Equal(48600, first.PresentationTime?.Value);
            Assert.Equal(45000, first.DecodeTime?.Value);
            byte[] saved = first.Data.ToArray();
            int packets = 1;
            while (await reader.ReadPacketAsync() is MediaPacket packet)
            {
                packet.Dispose();
                packets++;
            }
            Assert.True(packets > 2);
            Assert.Null(await reader.ReadPacketAsync());
            await reader.DisposeAsync();
            Assert.False(source.IsDisposed);
            Assert.Equal(bytes.Length, source.Position);
            Assert.Equal(saved, first.Data.ToArray());
            first.Dispose();
            Assert.Equal(0, pool.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task UnboundedVideoKeepsElementaryCodesAndLeavesTheNextUnitIntact(bool withNextPacket)
        {
            byte[] elementary = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.m1v"));
            byte[] video = Enumerable.Repeat(elementary, 14).SelectMany(data => data).ToArray();
            byte[] tail = withNextPacket ? [0, 0, 1, 0xe0, 0, 3, 15, 0x13, 0x14, 0, 0, 1, 0xb9] : [];
            byte[] program = [0, 0, 1, 0xe0, 0, 0, 0x80, 0, 4, 0, 0, 1, 0xc0, .. video, .. tail];
            MediaBufferAllocator allocator = new(1 << 20);
            await using ShortReadSource source = new(program);
            await using (IContainerReader reader = await Progressive.OpenAsync(source, allocator))
            {
                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(video, first.Data.ToArray());
                if (withNextPacket)
                {
                    using MediaPacket second = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                    Assert.Equal(new byte[] { 0x13, 0x14 }, second.Data.ToArray());
                }
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task DiscoveryReadsSplitSequenceExtensionsBeforeSelectingTheDecoder()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport", "mixed.mpg"));
            int start = bytes.AsSpan().IndexOf((ReadOnlySpan<byte>)[0, 0, 1, 0xb3]);
            byte[] first = [0, 0, 1, 0xe0, 0, 13, 15, .. bytes[start..(start + 12)]];
            byte[] next = [0, 0, 1, 0xe0, 0, 17, 15, .. bytes[(start + 12)..(start + 28)]];
            MediaBufferAllocator pool = new(1 << 20);
            await using ShortReadSource source = new([.. first, .. next, .. bytes]);
            await using (IContainerReader reader = await Progressive.OpenSelectedAsync(source, pool, new(MediaKind.Video)))
            {
                Assert.Equal(StreamFormats.Mpeg2Video, Assert.Single(reader.Streams).Format);
                Assert.Equal(first.Length + next.Length, source.Position);
            }
            Assert.Equal(0, pool.AllocatedBytes);
        }

        [Fact]
        public async Task BlockedRefillCanBeCancelledWithoutClosingTheProducer()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg"));
            using CountingMemoryPool rentals = new();
            MediaBufferAllocator pool = new(1 << 20, rentals);
            await using GatedByteSource source = new(bytes);
            await using IContainerReader reader = await Progressive.OpenAsync(source, pool);
            source.GateReads = true;
            using CancellationTokenSource stop = new();
            Task read = DrainAsync();
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
            await reader.DisposeAsync();
            Assert.False(source.IsDisposed);
            Assert.True(rentals.Rentals > 0);
            Assert.Equal(rentals.Rentals, rentals.Returns);
            Assert.Equal(0, pool.AllocatedBytes);

            async Task DrainAsync()
            {
                while (await reader.ReadPacketAsync(stop.Token) is MediaPacket packet)
                {
                    packet.Dispose();
                }
            }
        }

        [Fact]
        public async Task RetainedPacketCountsAgainstTheParentBudgetUntilRelease()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg"));
            MediaBufferAllocator parent = new(4096);
            await using ShortReadSource source = new(bytes, 4096);
            await using IContainerReader reader = await Progressive.OpenAsync(source, parent.CreateScope(long.MaxValue));
            using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            using MediaPacket second = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            second.Dispose();
            await Assert.ThrowsAsync<MediaMemoryLimitException>(() => reader.ReadPacketAsync().AsTask());
            await reader.DisposeAsync();
            Assert.Equal(4096, parent.AllocatedBytes);
            first.Dispose();
            Assert.Equal(0, parent.AllocatedBytes);
        }

        [Fact]
        public async Task FailedOpeningReleasesQueuedPacketsAndLeavesTheSourceBorrowed()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg"));
            MediaBufferAllocator pool = new(1 << 20);
            await using ShortReadSource source = new(bytes[..2150], 137);
            await Assert.ThrowsAsync<InvalidDataException>(() => Progressive.OpenAsync(source, pool).AsTask());
            Assert.False(source.IsDisposed);
            Assert.Equal(0, pool.AllocatedBytes);
        }
    }
}
