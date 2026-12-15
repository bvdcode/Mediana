// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Matroska;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Tests
{
    public class ContainerSessionRewindTests
    {
        [Fact]
        public async Task RewindReplaysThePrefixBeforeCompletionAndKeepsTheSameReadBudget()
        {
            MediaBufferAllocator allocator = new(1 << 20);
            await using AppendableByteSource source = new(allocator, 4);
            source.Append("TESTab"u8);
            Assert.Equal(1, await source.ReadAsync(new byte[1]));
            FixtureContainerFactory factory = new();
            MediaEngine engine = new MediaEngineBuilder().AddContainer(factory).Build();
            await using ContainerSession session = await engine.OpenContainerAsync(source, allocator, new() { MaxPacketReads = 3 });
            Assert.True(session.CanRewind);
            FixtureContainer original = Assert.IsType<FixtureContainer>(factory.LastReader);
            using MediaPacket packet = Assert.IsType<MediaPacket>(await session.ReadPacketAsync());
            await session.RewindAsync();
            Assert.True(original.IsDisposed);
            Assert.False(await session.VisitPacketsAsync(view =>
            {
                Assert.Equal(packet.Data.Span[0], view.Data[0]);
                return false;
            }));
            using MediaPacket second = Assert.IsType<MediaPacket>(await session.ReadPacketAsync());
            Assert.Equal((byte)'b', second.Data.Span[0]);
            await session.RewindAsync();
            Assert.Throws<InvalidOperationException>(() => engine.OpenPlayback(session));
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.ReadPacketAsync().AsTask());
            await session.DisposeAsync();
            Assert.Equal(1, source.Position);
            Assert.Equal((byte)'a', packet.Data.Span[0]);
            second.Dispose();
            packet.Dispose();
            Assert.Equal(8, allocator.AllocatedBytes);
            await source.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("Matroska", "aac-lace-ebml.mka")]
        [InlineData("Mpeg1Video", "ipb.mpg")]
        public async Task CompletingInputPreservesForwardFramingOnRewind(string folder, string file)
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", folder, file));
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddContainer(new MpegPsReaderFactory(MpegSystemsReadMode.Progressive)).Build();
            await using AppendableByteSource source = new();
            source.Append(input);
            await using ContainerSession session = await engine.OpenContainerAsync(source);
            Assert.False(session.CanReadPacketsAt);
            source.Complete();
            List<(int Track, long? Pts, int Length)> first = [];
            List<(int Track, long? Pts, int Length)> second = [];
            await ReadAsync(first);
            await session.RewindAsync();
            Assert.False(session.CanReadPacketsAt);
            await ReadAsync(second);
            Assert.NotEmpty(first);
            Assert.Equal(first, second);
            Assert.Equal(0, source.Position);

            async Task ReadAsync(List<(int, long?, int)> packets)
            {
                Assert.True(await session.VisitPacketsAsync(view =>
                {
                    packets.Add((view.StreamIndex, view.PresentationTime?.Value, view.Data.Length));
                    return true;
                }));
            }
        }

        [Fact]
        public async Task AForwardOnlySourceCannotRewindAndKeepsReadingAfterRejection()
        {
            await using ShortReadSource source = new("TESTab"u8.ToArray());
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new FixtureContainerFactory()).Build();
            await using ContainerSession session = await engine.OpenContainerAsync(source);
            Assert.False(session.CanRewind);
            await Assert.ThrowsAsync<NotSupportedException>(() => session.RewindAsync().AsTask());
            using MediaPacket packet = Assert.IsType<MediaPacket>(await session.ReadPacketAsync());
            Assert.Equal((byte)'a', packet.Data.Span[0]);
        }
    }
}
