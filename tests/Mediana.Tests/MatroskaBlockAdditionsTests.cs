// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;

namespace Mediana.Tests
{
    public class MatroskaBlockAdditionsTests
    {
        [Fact]
        public async Task ExposesNativeMappingsAndRetainsSideDataAcrossReadsAndReaderDisposal()
        {
            byte[] mapping = Field(0x41E4, [.. Unsigned(0x41F0, 3), .. Unsigned(0x41E7, 4),
                .. Field(0x41A4, "test"u8), .. Field(0x41ED, [0xDE, 0xAD])]);
            byte[] additional = [.. Field(0xA6, Field(0xA5, [11])), .. Field(0xA6, [.. Field(0xA5, [22, 33]), .. Unsigned(0xEE, 3)])];
            byte[] document = Document(additional, mapping);
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(document);
            MediaPacketSideData retained;
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator, new() { ValidationMode = MediaValidationMode.Strict }))
            {
                MatroskaTrackInfo track = Assert.Single(reader.Tracks);
                MatroskaBlockAdditionMapping parsed = Assert.Single(track.BlockAdditionMappings);
                Assert.Equal(3ul, track.MaximumBlockAdditionId);
                Assert.Equal((3ul, 4ul, "test"), (parsed.Id.GetValueOrDefault(), parsed.Type, parsed.Name));
                Assert.Equal(new byte[] { 0xDE, 0xAD }, parsed.ExtraData.GetValueOrDefault().ToArray());

                using MediaPacket second = await reader.ReadPacketAtAsync(0, 1);
                Assert.Equal(new byte[] { 0xBB }, second.Data.ToArray());
                Assert.Equal(0, second.SideDataCount);
                using MediaPacket first = (await reader.ReadPacketAsync())!;
                Assert.Equal(new byte[] { 0xAA }, first.Data.ToArray());
                Assert.Equal(2, first.SideDataCount);
                Assert.Equal(new byte[] { 11 }, first.GetSideData(0).Data.ToArray());
                Assert.True(MatroskaBlockAdditional.TryGetId(first.GetSideData(0).Kind, out ulong id));
                Assert.Equal(1ul, id);
                using MediaPacket repeated = await reader.ReadPacketAtAsync(0, 0);
                Assert.True(repeated.TryGetSideData(MatroskaBlockAdditional.GetKind(3), out MediaPacketSideDataView sideData));
                Assert.Equal(new byte[] { 22, 33 }, sideData.Data.ToArray());
                retained = repeated.RetainSideData(1);
                using MediaPacket next = (await reader.ReadPacketAsync())!;
                Assert.Equal(second.Data.ToArray(), next.Data.ToArray());
                Assert.Null(await reader.ReadPacketAsync());
            }
            using (retained)
            {
                Assert.Equal(new byte[] { 22, 33 }, retained.Data.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task InvalidAdditionsReleaseEarlierPayloadsAndDoNotAdvanceTheReadCursor()
        {
            byte[] validMore = Field(0xA6, Field(0xA5, [11]));
            byte[][] invalid = [[], [.. validMore, .. validMore], Field(0xA6, Unsigned(0xEE, 1)),
                Field(0xA6, [.. Field(0xA5, []), .. Unsigned(0xEE, 0)]),
                Field(0xA6, [.. Field(0xA5, []), .. Unsigned(0xEE, 4)])];
            foreach (byte[] additions in invalid)
            {
                MediaBufferAllocator allocator = new(1 << 20);
                await using TrackingRandomAccessSource source = new(Document(additions));
                await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
                {
                    long allocated = allocator.AllocatedBytes;
                    await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPacketAsync().AsTask());
                    Assert.Equal(allocated, allocator.AllocatedBytes);
                    await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPacketAsync().AsTask());
                    Assert.Equal(allocated, allocator.AllocatedBytes);
                }
                Assert.Equal(0, allocator.AllocatedBytes);
            }
        }

        private static byte[] Document(byte[] additions, byte[]? mapping = null)
        {
            byte[] track = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 1), .. Unsigned(0x83, 0x11),
                .. Field(0x86, "S_TEXT/UTF8"u8), .. Unsigned(0x55EE, 3), .. mapping ?? []]);
            byte[] group = Field(0xA0, [.. Block(0xA1, flags: 4, payload: [1, 0xAA, 0xBB]), .. Field(0x75A1, additions)]);
            return MatroskaReaderTestData.Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, track),
                Cluster(Unsigned(0xE7, 0), group));
        }
    }
}
