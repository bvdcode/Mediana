// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Containers.Avi.Tests
{
    public class AviSeekIndexTests
    {
        [Theory]
        [InlineData(AviIndexKind.Standard)]
        [InlineData(AviIndexKind.Super)]
        [InlineData(AviIndexKind.Relative)]
        [InlineData(AviIndexKind.Absolute)]
        [InlineData(AviIndexKind.None)]
        public async Task HeadersAndPacketAddressesAreRetainedAcrossWindows(AviIndexKind kind)
        {
            byte[] data = AviTestData.Build(kind, records: true);
            TimeBase clock = new(1001, 30000);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using AviTestSource source = new(data, 5);
            await using (IContainerSeekIndex directory = await AviReader.OpenSeekIndexAsync(source, allocator))
            {
                Assert.Null(directory.Info.StreamInfo![0].PacketIndex);
                long opening = source.ReadBytes;
                await using IIndexedPacketTimingReader window = await directory.OpenVideoWindowAsync(0,
                    new(new(4, clock), new(5, clock)));
                Assert.True(source.ReadBytes > opening);
                Assert.Equal(1, window.GetPacketCount(0));
                Assert.Equal(new MediaTimestamp(4, clock), window.GetPacketTiming(0, 0).PresentationTime);
                long indexed = source.ReadBytes;
                await using IIndexedPacketTimingReader earlier = await directory.OpenVideoWindowAsync(0,
                    new(new(3, clock), new(4, clock)));
                Assert.Equal(indexed, source.ReadBytes);
                await using IIndexedPacketTimingReader full = await directory.OpenFullAsync();
                Assert.Equal(3, full.GetPacketCount(0));
                Assert.Equal(indexed, source.ReadBytes);
                using MediaPacket packet = await window.ReadPacketAtAsync(0, 0);
                using MediaPacket expected = await full.ReadPacketAtAsync(0, 1);
                Assert.Equal(expected.PresentationTime, packet.PresentationTime);
                Assert.Equal(expected.Data.ToArray(), packet.Data.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.Disposed);
        }

        [Fact]
        public async Task PartialLegacyIndexRecoversMissingFramesFromMovieChunks()
        {
            byte[] data = AviTestData.Build(AviIndexKind.Relative)[..^16];
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)(data.Length - 8));
            int index = data.AsSpan().IndexOf("idx1"u8);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(index + 4), 32);
            MediaBufferAllocator allocator = new(65536);
            await using AviTestSource source = new(data);
            await using IContainerSeekIndex directory = await AviReader.OpenSeekIndexAsync(source, allocator);
            await using IIndexedPacketTimingReader full = await directory.OpenFullAsync();
            Assert.Equal(3, full.GetPacketCount(0));
            using MediaPacket packet = await full.ReadPacketAtAsync(0, 2);
            Assert.Equal(new MediaTimestamp(5, new(1001, 30000)), packet.PresentationTime);
        }

        [Fact]
        public async Task IndexlessScanCanBeRetriedAfterReadingPartOfTheMovie()
        {
            byte[] bytes = AviTestData.Build(AviIndexKind.None);
            int firstChunk = bytes.AsSpan().IndexOf("movi"u8) + 4;
            int firstSize = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(firstChunk + 4));
            int secondChunk = firstChunk + 8 + firstSize + (firstSize & 1);
            IOException failure = new("The input stream temporarily stopped reading.");
            bool injectFailure = false;
            await using AviTestSource source = new(bytes, onOffset: offset =>
            {
                if (injectFailure && offset == secondChunk)
                {
                    injectFailure = false;
                    throw failure;
                }
            });
            MediaBufferAllocator allocator = new(65536);
            await using (IContainerSeekIndex directory = await AviReader.OpenSeekIndexAsync(source, allocator))
            {
                injectFailure = true;
                Assert.Same(failure, await Assert.ThrowsAsync<IOException>(async () =>
                {
                    await using IIndexedPacketTimingReader unused = await directory.OpenFullAsync();
                }));
                await using IIndexedPacketTimingReader reader = await directory.OpenFullAsync();
                Assert.Equal(3, reader.GetPacketCount(0));
                Assert.Equal(new MediaTimestamp(5, new(1001, 30000)), reader.GetPacketTiming(0, 2).PresentationTime);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("h264-annexb.avi")]
        [InlineData("h264-avcc.avi")]
        [InlineData("h264-annexb.avi", true)]
        [InlineData("h264-avcc.avi", true)]
        public async Task ReorderedPicturesKeepOriginalPresentationSlotsAcrossRandomSeeks(string name, bool omitIndex = false)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", name));
            if (omitIndex)
            {
                int index = bytes.AsSpan().LastIndexOf("idx1"u8);
                Assert.True(index > 0);
                "JUNK"u8.CopyTo(bytes.AsSpan(index));
            }
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            await using AviTestSource source = new(bytes);
            await using (IContainerSeekIndex directory = await AviReader.OpenSeekIndexAsync(source, allocator))
            await using (AviReader full = await AviReader.OpenAsync(source, allocator))
            {
                foreach (int second in new[] { 3, 0, 2, 1, 3 })
                {
                    TimeBase clock = new(1, 1);
                    await using IIndexedPacketTimingReader range = await directory.OpenVideoWindowAsync(0,
                        new(new(second, clock), new(second + 1, clock)));
                    Assert.Equal(12, range.GetPacketCount(0));
                    long before = source.ReadBytes;
                    await using IIndexedPacketTimingReader repeat = await directory.OpenVideoWindowAsync(0,
                        new(new(second, clock), new(second + 1, clock)));
                    Assert.Equal(before, source.ReadBytes);
                    Assert.Equal(range.GetPacketTiming(0, 0), repeat.GetPacketTiming(0, 0));
                    Assert.True(range.GetPacketTiming(0, 0).IsKeyFrame);
                    for (int i = 0; i < 12; i++)
                    {
                        using MediaPacket actual = await range.ReadPacketAtAsync(0, i);
                        using MediaPacket reference = await full.ReadPacketAtAsync(0, second * 12 + i);
                        Assert.Equal(reference.PresentationTime, actual.PresentationTime);
                        Assert.True(actual.DecodeTime!.Value.CompareTo(actual.PresentationTime!.Value) <= 0);
                        Assert.Equal(reference.Data.ToArray(), actual.Data.ToArray());
                    }
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
