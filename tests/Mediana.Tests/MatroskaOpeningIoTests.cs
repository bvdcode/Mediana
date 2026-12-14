// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaOpeningIoTests
    {
        [Fact]
        public async Task OpeningInterleavedTracksDoesNotRewindAfterTheLastCluster()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "movie-two-audio.mkv"));
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(input);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                Assert.Equal(3, reader.Streams.Count);
                AssertForward(source.Reads);
                Assert.True(source.Reads.Sum(read => read.Length) < input.Length / 10);
                source.Reads.Clear();
                foreach (EncodedStreamInfo stream in reader.Streams)
                {
                    int track = stream.StreamIndex;
                    long count = reader.GetPacketCount(track);
                    Assert.True(count > 1);
                    Assert.True(await reader.GetPacketSizeAsync(track, count - 1) > 0);
                    Assert.NotNull(reader.GetPacketTiming(track, 0).PresentationTime);
                }
                Assert.Empty(source.Reads);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("V_VP8", 0x51, 0x41, 3)]
        [InlineData("V_VP9", 0x82, 0x80, 2)]
        public async Task ReadsDisplayFlagsAlongsideWideBlockHeaders(string codec, byte visible, byte hidden, int payloadBytes)
        {
            byte[] frame = new byte[8192];
            byte[][] blocks = new byte[18][];
            for (int i = 0; i < blocks.Length; i++)
            {
                frame[0] = i % 3 == 1 ? hidden : visible;
                blocks[i] = Block(timestamp: (short)(40 * i), payload: frame);
            }
            byte[] input = MatroskaVideoTestData.Document(codec, 40_000_000, blocks);
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(input);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                Assert.Equal(blocks.Length, reader.GetPacketCount(0));
                Assert.Equal(12, reader.GetPresentationUnitCount(0));
                Assert.Equal(2, reader.GetPresentationUnit(0, 1).PacketIndex);
                (long Offset, int Length)[] reads = source.Reads.ToArray();
                AssertForward(reads);
                source.Reads.Clear();
                for (int packet = 0; packet < blocks.Length; packet++)
                {
                    Assert.Equal(frame.Length, await reader.GetPacketSizeAsync(0, packet));
                    Assert.Empty(source.Reads);
                    using MediaPacket data = await reader.ReadPacketAtAsync(0, packet);
                    (long offset, int length) = Assert.Single(source.Reads);
                    long overlap = reads.Sum(read => Math.Max(0, Math.Min(offset + length, read.Offset + read.Length) -
                        Math.Max(offset, read.Offset)));
                    Assert.Equal(payloadBytes, overlap);
                    source.Reads.Clear();
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task IndexesEachLacedVp9MemberAndVerifiesSuperframeVisibility()
        {
            byte[] superframe = [0x80, 0x82, 0xc1, 1, 1, 0xc1];
            byte[] input = MatroskaVideoTestData.Document("V_VP9", 40_000_000,
                Block(flags: 0x84, payload: [1, 0x80, 0, 0, 0, 0, 0, .. superframe]));
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(input, maxRead: 2);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                Assert.Equal(2, reader.GetPacketCount(0));
                Assert.Equal(1, reader.GetPresentationUnitCount(0));
                Assert.Equal(1, reader.GetPresentationUnit(0, 0).PacketIndex);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            superframe[0] = 0x82;
            await RejectOpenAsync<NotSupportedException>(MatroskaVideoTestData.Document("V_VP9", 40_000_000,
                Block(payload: superframe)));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task PreservesUnknownClusterBoundariesAndLateTracks(bool lateTracks, bool verifyCrc)
        {
            byte[] timestamp = Unsigned(0xE7, 0);
            byte[] first = [0x1F, 0x43, 0xB6, 0x75, 0xFF, .. timestamp,
                .. Block(track: 5, payload: new byte[8192]), .. Block(track: 5, timestamp: 1, payload: new byte[8192])];
            byte[] second = Cluster(Unsigned(0xE7, 2), Block(track: 5, payload: [77]));
            byte[] data = Document(Field(0x1549A966, InfoFields), lateTracks ? first : Tracks,
                lateTracks ? Tracks : first, second);
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(data);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator,
                new() { VerifyMediaChecksums = verifyCrc }))
            {
                if (!lateTracks && !verifyCrc)
                {
                    AssertForward(source.Reads);
                }
                Assert.Equal(3, reader.GetPacketCount(0));
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, 2);
                Assert.Equal(77, packet.Data.Span[0]);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void AssertForward(IEnumerable<(long Offset, int Length)> reads)
        {
            long furthest = 0;
            foreach ((long offset, int length) in reads)
            {
                Assert.True(furthest - offset < 1024, $"Read at {offset} after reaching {furthest}.");
                furthest = Math.Max(furthest, offset + length);
            }
        }
    }
}
