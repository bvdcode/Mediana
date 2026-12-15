// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Matroska;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class ContainerProbeReadTests
    {
        private static MediaEngineBuilder Readers() => new MediaEngineBuilder()
            .AddContainer(new MpegPsReaderFactory(MpegSystemsReadMode.Progressive))
            .AddContainer(new MatroskaReaderFactory());

        [Theory]
        [InlineData("Mpeg1Video", "ipb.mpg")]
        [InlineData("Matroska", "movie-two-audio.mkv")]
        public async Task ShortFirstReadIsReplayedWithoutWaitingForAFullWindow(string folder, string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", folder, file));
            const int chunk = 8192;
            Assert.True(bytes.Length > chunk);
            await using ShortReadSource source = new(bytes, chunk);
            await using ContainerSession session = await Readers().Build().OpenContainerAsync(source);
            using MediaPacket packet = Assert.IsType<MediaPacket>(await session.ReadPacketAsync());
            Assert.NotEmpty(packet.Data.ToArray());
            Assert.Equal(1, source.ReadCount);
            Assert.Equal(chunk, source.Position);
            Assert.True(source.FirstRequest > chunk);
        }

        [Theory]
        [InlineData(5)]
        [InlineData(512)]
        public async Task ForwardProbeHonorsConfiguredCapacityAndReturnsTheRental(int limit)
        {
            MediaBufferAllocator allocator = new(long.MaxValue);
            await using ShortReadSource source = new(new byte[8192], 2048);
            await Assert.ThrowsAsync<NotSupportedException>(() => Readers().Build().OpenContainerAsync(source, allocator,
                new() { MaxProbeBytes = limit }).AsTask());
            Assert.Equal(limit, source.FirstRequest);
            Assert.Equal(limit, source.Position);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task BoundedParentsAndCustomPoolsKeepTheSignatureSizedRequest()
        {
            using CountingMemoryPool pool = new();
            MediaBufferAllocator[] budgets = [new(5), new(long.MaxValue, pool)];
            foreach (MediaBufferAllocator allocator in budgets)
            {
                await using ShortReadSource source = new(new byte[8192], 2048);
                await Assert.ThrowsAsync<NotSupportedException>(() =>
                    Readers().Build().OpenContainerAsync(source, allocator, new()).AsTask());
                Assert.Equal(5, source.FirstRequest);
                Assert.Equal(0, allocator.AllocatedBytes);
            }
            Assert.Equal(pool.Rentals, pool.Returns);
        }

        [Fact]
        public async Task EveryReaderMustOptInBeforeForwardProbesMayReadAhead()
        {
            MediaEngine engine = Readers().AddContainer(new FixtureContainerFactory()).Build();
            await using ShortReadSource source = new("TESTabcdefghij"u8.ToArray(), 16);
            await using ContainerSession session = await engine.OpenContainerAsync(source);
            Assert.Equal(5, source.Position);
        }

        [Fact]
        public async Task RandomAccessOnlyRequestsTheSignatureForRecognition()
        {
            await using TrackingRandomAccessSource source = new(new byte[8192]);
            await Assert.ThrowsAsync<NotSupportedException>(() => Readers().Build().OpenContainerAsync(source).AsTask());
            Assert.Equal((0L, 5), Assert.Single(source.Reads));
        }
    }
}
