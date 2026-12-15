// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Containers;
using Mediana.Containers.Mxf;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Tests
{
    public partial class MxfTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OpeningAvcReadsOnlyTheSlicePrefixInsidePredictivePictures(bool combine)
        {
            byte[] data = await File.ReadAllBytesAsync(PathOf("av.mxf"));
            await using TrackingRandomAccessSource source = new(data);
            MxfReaderFactory factory = new(new() { CoalesceAvcHeaders = combine });
            await using IContainerReader reader = await factory.OpenAsync(source, new(1 << 20));
            IIndexedPacketRangeReader packets = Assert.IsAssignableFrom<IIndexedPacketRangeReader>(reader);
            int openingReads = source.Reads.Count;
            byte[] prefix = new byte[5];
            Assert.Equal(5, await packets.ReadPacketPrefixAtAsync(0, 1, prefix));
            Assert.Equal(new byte[] { 0, 0, 0, 1, 0x41 }, prefix);
            long start = source.Reads[^1].Offset;
            const int KlvHeaderBytes = 20;
            (long offset, int bytes) = Assert.Single(source.Reads.Take(openingReads),
                read => read.Offset < start + prefix.Length && read.Offset + read.Length > start - KlvHeaderBytes);
            Assert.Equal(start - KlvHeaderBytes, offset);
            Assert.True(bytes >= KlvHeaderBytes + prefix.Length);
            int length = Assert.IsType<int>(await packets.GetPacketSizeAsync(0, 1));
            Assert.DoesNotContain(source.Reads.Take(openingReads),
                read => read.Offset < start + length && read.Offset + read.Length > start + length / 2);
        }

        [Fact]
        public async Task ClipHeaderGroupingReducesRequestsAndPreservesTheCompleteAvcIndex()
        {
            byte[] data = await InflateAsync("avc-atom.mxf.gz");
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource separate = new(data);
            await using TrackingRandomAccessSource grouped = new(data);
            MxfReaderFactory factory = new(new() { CoalesceAvcHeaders = true });
            await using (IContainerReader first = await new MxfReaderFactory().OpenAsync(separate, allocator))
            await using (IContainerReader second = await factory.OpenAsync(grouped, allocator))
            {
                IIndexedPacketTimingReader sparse = Assert.IsAssignableFrom<IIndexedPacketTimingReader>(first);
                IIndexedPacketTimingReader combined = Assert.IsAssignableFrom<IIndexedPacketTimingReader>(second);
                Assert.Equal(75, sparse.GetPacketCount(0));
                Assert.Equal(75, combined.GetPacketCount(0));
                int reads = grouped.Reads.Count;
                Assert.True(reads < separate.Reads.Count / 2);
                Assert.True(separate.Reads.Sum(read => read.Length) < grouped.Reads.Sum(read => read.Length));
                Assert.All(grouped.Reads, read => Assert.InRange(read.Length, 1, 4096));
                for (int i = 0; i < 75; i++)
                {
                    ContainerPacketTiming timing = combined.GetPacketTiming(0, i);
                    Assert.Equal(sparse.GetPacketTiming(0, i), timing);
                    Assert.Equal(i % 25 == 0, timing.IsKeyFrame);
                }
                Assert.Equal(new MediaTimestamp(3, Clock), combined.GetPacketTiming(0, 1).PresentationTime);
                Assert.Equal(50, combined.FindSeekPoint(0, new(68, Clock), 75)?.PacketIndex);
                Assert.Equal(reads, grouped.Reads.Count);
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                while (await second.ReadPacketAsync() is { } packet)
                {
                    using (packet) { hash.AppendData(packet.Data.Span); }
                }
                Assert.Equal("FD269BB469330CD5DCDB16D018C12712338EB4A03AB7A9E7D5D32808E312114A",
                    Convert.ToHexString(hash.GetHashAndReset()));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ClipHeaderHintsCannotCreateOrHideRandomAccessPictures(bool combine)
        {
            byte[] data = await InflateAsync("avc-atom.mxf.gz");
            int batch = data.AsSpan().LastIndexOf(Convert.FromHexString("3F0A046D0000004B0000000F"));
            Assert.True(batch > 0);
            const int stride = 15;
            int flags = batch + 12 + 2;
            data[flags + 24 * stride] = 0xc4;
            data[flags + 25 * stride] = 0x26;
            await using TrackingRandomAccessSource source = new(data, 11);
            MxfReaderFactory factory = new(new() { CoalesceAvcHeaders = combine });
            await using IContainerReader reader = await factory.OpenAsync(source, new(1 << 20));
            IIndexedPacketTimingReader index = Assert.IsAssignableFrom<IIndexedPacketTimingReader>(reader);
            Assert.False(index.GetPacketTiming(0, 24).IsKeyFrame);
            Assert.True(index.GetPacketTiming(0, 25).IsKeyFrame);
            Assert.Equal(25, index.FindSeekPoint(0, new(28, Clock), 75)?.PacketIndex);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task MissingSliceCannotConsumeTheNextClipPicture(bool combine)
        {
            byte[] data = await InflateAsync("avc-atom.mxf.gz");
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(data);
            await using (IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, allocator))
            {
                IIndexedPacketRangeReader packets = Assert.IsAssignableFrom<IIndexedPacketRangeReader>(reader);
                using MediaPacket packet = await packets.ReadPacketAtAsync(0, 2);
                data.AsSpan((int)source.Reads[^1].Offset, packet.Data.Length).Clear();
            }
            MxfReaderFactory factory = new(new() { CoalesceAvcHeaders = combine });
            await Assert.ThrowsAsync<InvalidDataException>(() => factory.OpenAsync(source, allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
