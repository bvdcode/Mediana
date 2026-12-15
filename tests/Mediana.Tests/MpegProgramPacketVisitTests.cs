// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Tests
{
    public class MpegProgramPacketVisitTests
    {
        private static readonly MediaEngine Engine = new MediaEngineBuilder()
            .AddContainer(new MpegPsReaderFactory(MpegSystemsReadMode.Progressive)).Build();

        [Theory]
        [InlineData(1)]
        [InlineData(4096)]
        [InlineData(8191)]
        public async Task ViewsMatchOwnedPacketsAcrossRefillsAndCursorChanges(int chunk)
        {
            byte[] bytes = await ProgramAsync();
            await using ShortReadSource source = new(bytes, chunk);
            await using ContainerSession session = await Engine.OpenContainerAsync(source);
            await using ReadOnlyMemoryByteSource reference = new(bytes);
            await using ContainerSession expected = await Engine.OpenContainerAsync(reference);

            Assert.False(await session.VisitPacketsAsync(_ => false));
            using MediaPacket first = Assert.IsType<MediaPacket>(await expected.ReadPacketAsync());
            using MediaPacket second = Assert.IsType<MediaPacket>(await session.ReadPacketAsync());
            using MediaPacket expectedSecond = Assert.IsType<MediaPacket>(await expected.ReadPacketAsync());
            Assert.Equal(expectedSecond.Data.ToArray(), second.Data.ToArray());
            int count = 0;
            MediaPacket? saved = null;
            Assert.False(await session.VisitPacketsAsync(view =>
            {
                if (++count < 4) { return true; }
                saved = view.Retain();
                return false;
            }));
            using MediaPacket retained = Assert.IsType<MediaPacket>(saved);
            for (int i = 1; i < count; i++)
            {
                using MediaPacket skipped = Assert.IsType<MediaPacket>(await expected.ReadPacketAsync());
            }
            using MediaPacket original = Assert.IsType<MediaPacket>(await expected.ReadPacketAsync());
            using MediaPacket next = Assert.IsType<MediaPacket>(await session.ReadPacketAsync());
            using MediaPacket expectedNext = Assert.IsType<MediaPacket>(await expected.ReadPacketAsync());
            Assert.Equal(expectedNext.Data.ToArray(), next.Data.ToArray());
            Assert.True(await session.VisitPacketsAsync(_ => true));
            Assert.Null(await session.ReadPacketAsync());
            Assert.Equal(bytes.Length, source.Position);
            await session.DisposeAsync();
            Assert.Equal(original.StreamIndex, retained.StreamIndex);
            Assert.Equal(original.PresentationTime, retained.PresentationTime);
            Assert.Equal(original.DecodeTime, retained.DecodeTime);
            Assert.Equal(original.Data.ToArray(), retained.Data.ToArray());
            retained.Dispose();
            second.Dispose();
            next.Dispose();
            Assert.Equal(0, session.AllocatedBufferBytes);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(5)]
        public async Task ReadBudgetStopsBeforeNextPacketInOpeningQueueOrInputWindow(int limit)
        {
            await using ShortReadSource source = new(await ProgramAsync(), 512);
            await using ContainerSession session = await Engine.OpenContainerAsync(source, new() { MaxPacketReads = limit });
            int count = 0;
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.VisitPacketsAsync(view =>
            {
                count++;
                Assert.False(view.Data.IsEmpty);
                return true;
            }).AsTask());
            Assert.Equal(limit, count);
            await session.DisposeAsync();
            Assert.Equal(0, session.AllocatedBufferBytes);
        }

        [Fact]
        public async Task UnboundedViewsExpandBothClocksAcrossAnUntimedPacketAndWrap()
        {
            const long wrap = 1L << 33;
            byte[] first = new byte[19];
            byte[] last = new byte[14];
            Assert.Equal(first.Length, MpegTsPes.Write(first, 0xe0, 1, wrap + 2, wrap - 1, true));
            Assert.Equal(last.Length, MpegTsPes.Write(last, 0xe0, 1, wrap + 3, wrap + 3, true));
            byte[] bytes = [
                0, 0, 1, 0xba, 0x21, 0, 1, 0, 1, 0x80, 0x0d, 0xd3,
                .. first, 11, 0, 0, 1, 0xe0, 0, 2, 15, 22, .. last, 33, 0, 0, 1, 0xb9];
            await using ShortReadSource source = new(bytes, 1);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(
                new MpegPsReaderFactory(MpegSystemsReadMode.Progressive) { StreamDiscoveryBytes = 0 }).Build();
            await using ContainerSession session = await engine.OpenContainerAsync(source);
            List<(byte Payload, long? Pts, long? Dts)> actual = [];
            Assert.True(await session.VisitPacketsAsync(view =>
            {
                Assert.Equal(1, view.Data.Length);
                actual.Add((view.Data[0], view.PresentationTime?.Value, view.DecodeTime?.Value));
                return true;
            }));
            List<(byte, long?, long?)> expected = [(11, wrap + 2, wrap - 1), (22, null, null), (33, wrap + 3, wrap + 3)];
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(17)]
        [InlineData(4096)]
        public async Task BufferedVisitsResumeAcrossAnUnboundedPacketAndRetainCorrectOffsets(int chunk)
        {
            byte[] bytes = [
                0, 0, 1, 0xba, 0x21, 0, 1, 0, 1, 0x80, 0x0d, 0xd3,
                0, 0, 1, 0xe0, 0, 2, 15, 1,
                0, 0, 1, 0xe0, 0, 2, 15, 2,
                0, 0, 1, 0xbe, 0, 2, 0xff, 0xff,
                0, 0, 1, 0xe0, 0, 2, 15, 3,
                0, 0, 1, 0xe0, 0, 0, 0x80, 0, 0, 4, 0, 0, 1, 0xb3, 5,
                0, 0, 1, 0xe0, 0, 2, 15, 6,
                0, 0, 1, 0xb9];
            await using ShortReadSource source = new(bytes, chunk);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(
                new MpegPsReaderFactory(MpegSystemsReadMode.Progressive) { StreamDiscoveryBytes = 0 }).Build();
            await using ContainerSession session = await engine.OpenContainerAsync(source);
            MediaPacket? third = null;
            List<byte> order = [];
            Assert.False(await session.VisitPacketsAsync(view =>
            {
                order.Add(view.Data[0]);
                if (order.Count == 3) { third = view.Retain(); }
                if (order.Count < 4) { return true; }
                Assert.Equal(new byte[] { 4, 0, 0, 1, 0xb3, 5 }, view.Data.ToArray());
                return false;
            }));
            using MediaPacket saved = Assert.IsType<MediaPacket>(third);
            using MediaPacket next = Assert.IsType<MediaPacket>(await session.ReadPacketAsync());
            Assert.Equal(6, Assert.Single(next.Data.ToArray()));
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, order);
            Assert.True(await session.VisitPacketsAsync(_ => false));
            await session.DisposeAsync();
            Assert.Equal(3, Assert.Single(saved.Data.ToArray()));
        }

        [Fact]
        public async Task TruncatedSystemHeaderAfterBufferedPacketsIsNotAnEndOfStream()
        {
            byte[] bytes = await ProgramAsync();
            byte[] broken = [.. bytes, 0, 0, 1, 0xba, 0x21];
            await using ShortReadSource source = new(broken, broken.Length);
            await using ContainerSession session = await Engine.OpenContainerAsync(source);
            int count = 0;
            await Assert.ThrowsAsync<InvalidDataException>(() => session.VisitPacketsAsync(_ =>
            {
                count++;
                return true;
            }).AsTask());
            Assert.True(count > 2);
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.ReadPacketAsync().AsTask());
        }

        [Fact]
        public async Task UnretainedViewsReuseOneRentalUntilAPacketIsKept()
        {
            await using ShortReadSource source = new(await ProgramAsync(), 173);
            using CountingMemoryPool rentals = new(0xcd);
            MediaBufferAllocator allocator = new(1 << 20, rentals);
            await using ContainerSession session = await Engine.OpenContainerAsync(source, allocator, new());
            int count = 0;
            Assert.False(await session.VisitPacketsAsync(_ => ++count < 5));
            int initial = rentals.Rentals;
            int position = source.Position;
            MediaPacket? saved = null;
            Assert.False(await session.VisitPacketsAsync(view =>
            {
                if (++count < 9) { return true; }
                saved = view.Retain();
                return false;
            }));
            using MediaPacket retained = Assert.IsType<MediaPacket>(saved);
            byte[] copy = retained.Data.ToArray();
            Assert.True(source.Position > position + 4096);
            Assert.Equal(initial, rentals.Rentals);
            Assert.True(await session.VisitPacketsAsync(_ => true));
            Assert.Equal(initial + 1, rentals.Rentals);
            await session.DisposeAsync();
            Assert.Equal(copy, retained.Data.ToArray());
            Assert.Equal(1, rentals.Rentals - rentals.Returns);
            retained.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task CancellationDuringARefillDoesNotLeakTheInputWindow()
        {
            await using GatedByteSource source = new(await ProgramAsync()) { Length = null };
            using CountingMemoryPool rentals = new();
            MediaBufferAllocator allocator = new(1 << 20, rentals);
            await using ContainerSession session = await Engine.OpenContainerAsync(source, allocator, new());
            using CancellationTokenSource stop = new();
            int visits = 0;
            Task<bool> scan = session.VisitPacketsAsync(_ =>
            {
                if (++visits == 4) { source.GateReads = true; }
                return true;
            }, stop.Token).AsTask();
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.ReadPacketAsync().AsTask());
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.DisposeAsync().AsTask());
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);
            await session.DisposeAsync();
            Assert.False(source.IsDisposed);
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Equal(rentals.Rentals, rentals.Returns);
        }

        private static Task<byte[]> ProgramAsync() =>
            File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg"));
    }
}
