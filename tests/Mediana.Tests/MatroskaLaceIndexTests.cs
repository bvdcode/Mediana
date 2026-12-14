// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Containers.Matroska;
using Mediana.Core.Memory;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaLaceIndexTests
    {
        [Fact]
        public async Task VariableLacesChargeOnlyInternalBoundariesAndReleasePagesOnFailure()
        {
            byte[] data = Cluster(Unsigned(0xE7, 0), Block(flags: 0x82, payload: [3, 1, 0, 2, 10, 20, 21, 30]));
            int bytes = Unsafe.SizeOf<MatroskaIndexedBlock>() + Unsafe.SizeOf<MatroskaTrackBlock>() + sizeof(ulong) + 3 * sizeof(long);
            MediaBufferAllocator allocator = new(ScratchBytes + bytes);
            await using EbmlElementTestSource source = new(data);
            using (MatroskaPacketIndex index = await BuildAsync(source, allocator, options: Options with { MaximumIndexBytes = bytes }))
            {
                Assert.Equal(bytes, allocator.AllocatedBytes);
                Assert.Equal(new MatroskaFrameRange(data.Length - 3, 0), index.GetFrame(index.Locate(0, 1)));
                Assert.Equal(new MatroskaFrameRange(data.Length - 3, 2), index.GetFrame(index.Locate(0, 2)));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            await RejectBuildAsync<NotSupportedException>(data, options: Options with { MaximumIndexBytes = bytes - 1 });
            await RejectBuildAsync<NotSupportedException>(data, options: Options with { MaximumIndexBytes = 2 * sizeof(long) });
            await RejectBuildAsync<MediaMemoryLimitException>(data, budget: ScratchBytes + bytes - 1);
        }

        [Fact]
        public async Task ReverseLookupAcrossLacePagesHandlesEmptyAndTruncatedRanges()
        {
            byte[] values = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
            byte[] xiph = [255, .. Enumerable.Repeat((byte)1, 255), .. values];
            byte[] ebml = [255, 0x81, .. Enumerable.Repeat((byte)0xBF, 254), .. values];
            byte[] data = Document(Field(0x1549A966, InfoFields), Tracks, Cluster(Unsigned(0xE7, 0),
                Block(track: 5, flags: 0x82, payload: xiph), Block(track: 5, flags: 0x86, payload: ebml),
                Block(track: 5, flags: 0x82, payload: xiph), Block(track: 5, flags: 0x86, payload: ebml),
                Block(track: 5, flags: 0x82, payload: [2, 0, 2, 70, 80])));
            MediaBufferAllocator allocator = new(131072);
            await using EbmlElementTestSource source = new(data) { MaximumRead = 1 };
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                long start = source.BytesRead;
                byte[] buffer = [0, 0xCC];
                Assert.Equal(0, await reader.GetPacketSizeAsync(0, 1024));
                Assert.Equal(0, await reader.ReadPacketRangeAtAsync(0, 1026, 0, buffer));
                Assert.Equal(start, source.BytesRead);
                Assert.Equal(2, await reader.ReadPacketRangeAtAsync(0, 1025, 0, buffer));
                Assert.Equal(new byte[] { 70, 80 }, buffer);
                for (int packet = 1023; packet >= 0; packet--)
                {
                    Assert.Equal(1, await reader.GetPacketSizeAsync(0, packet));
                    Assert.Equal(1, await reader.ReadPacketRangeAtAsync(0, packet, 0, buffer));
                    Assert.Equal(values[packet % values.Length], buffer[0]);
                    Assert.Equal(80, buffer[1]);
                }
                Assert.Equal(start + 1026, source.BytesRead);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task EbmlOffsetsCanCrossFourGiBWithoutAllocatingThePayload()
        {
            const long payloadBytes = 3L * int.MaxValue + 2;
            byte[] blockHeader = [0x81, 0, 0, 0x86, 3, 0x08, 0x7F, 0xFF, 0xFF, 0xFF, 0xBF, 0xBF];
            byte[] cluster = [.. Unsigned(0xE7, 0), .. Header(0xA3, blockHeader.Length + payloadBytes), .. blockHeader];
            byte[] header = [.. Header(0x1F43B675, cluster.Length + payloadBytes), .. cluster];
            byte[] prefix = [.. header, .. new byte[256]];
            await using EbmlElementTestSource source = new(prefix)
            {
                Length = header.Length + payloadBytes
            };
            MediaBufferAllocator allocator = new(16384);
            using (MatroskaPacketIndex index = await BuildAsync(source, allocator, options: Options with { MaximumFrameBytes = int.MaxValue }))
            {
                source.ReadBoundary = 0;
                Assert.Equal(payloadBytes, index.GetPayloadBytes(0));
                Assert.Equal(new MatroskaFrameRange(header.Length + 2L * int.MaxValue, int.MaxValue), index.GetFrame(index.Locate(0, 2)));
                Assert.Equal(new MatroskaFrameRange(header.Length + payloadBytes - 2, 2), index.GetFrame(index.Locate(0, 3)));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
