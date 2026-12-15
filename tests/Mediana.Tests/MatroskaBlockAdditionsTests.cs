// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;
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
        public async Task PacketVisitorCanRetainSideDataBeyondTheSession()
        {
            byte[] document = Document(Field(0xA6, Field(0xA5, [11, 22])));
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory()).Build();
            await using TrackingRandomAccessSource source = new(document);
            await using ContainerSession session = await engine.OpenContainerAsync(source);
            MediaPacket? saved = null;
            Assert.False(await session.VisitPacketsAsync(view =>
            {
                Assert.Equal(1, view.SideDataCount);
                Assert.Equal(new byte[] { 11, 22 }, view.GetSideData(0, out string kind).ToArray());
                Assert.Equal(MatroskaBlockAdditional.GetKind(1), kind);
                saved = view.Retain();
                return false;
            }));
            using MediaPacket retained = Assert.IsType<MediaPacket>(saved);
            await session.DisposeAsync();
            Assert.Equal(new byte[] { 11, 22 }, retained.GetSideData(0).Data.ToArray());
            retained.Dispose();
            Assert.Equal(0, session.AllocatedBufferBytes);
        }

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

        [Theory]
        [InlineData(MediaValidationMode.Compatible, 0, true)]
        [InlineData(MediaValidationMode.Strict, 4, false)]
        public async Task WebmVp9RetainsT35SideDataAcrossSequentialAndIndexedReads(
            MediaValidationMode mode, int maximumId, bool expectWarning)
        {
            byte[] t35 = [0xb5, 0, 0x3c, 0, 1, 4, 0];
            byte[] document = VpxDocument("webm", "V_VP9", maximumId, BlockMore(4, t35));
            List<string> warnings = [];
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(document);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator,
                new() { ValidationMode = mode, WarningHandler = warnings.Add }))
            {
                Assert.Equal((ulong)maximumId, Assert.Single(reader.Tracks).MaximumBlockAdditionId);
                Assert.Empty(warnings);
                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(1, first.SideDataCount);
                MediaPacketSideDataView metadata = first.GetSideData(0);
                Assert.Equal(MatroskaBlockAdditional.GetKind(4), metadata.Kind);
                Assert.Equal(t35, metadata.Data.ToArray());
                using MediaPacket repeated = await reader.ReadPacketAtAsync(0, 0);
                Assert.True(repeated.TryGetSideData(metadata.Kind, out MediaPacketSideDataView indexedMetadata));
                Assert.Equal(t35, indexedMetadata.Data.ToArray());
                Assert.Null(await reader.ReadPacketAsync());
                if (expectWarning)
                {
                    Assert.Contains("ITU-T T.35 BlockAddID 4", Assert.Single(warnings), StringComparison.Ordinal);
                }
                else
                {
                    Assert.Empty(warnings);
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("webm", "V_VP9", MediaValidationMode.Strict, 0, 4, false)]
        [InlineData("matroska", "V_VP9", MediaValidationMode.Compatible, 0, 4, false)]
        [InlineData("webm", "V_VP8", MediaValidationMode.Compatible, 0, 4, false)]
        [InlineData("webm", "V_VP9", MediaValidationMode.Compatible, 3, 4, false)]
        [InlineData("webm", "V_VP9", MediaValidationMode.Compatible, 0, 3, false)]
        [InlineData("webm", "V_VP9", MediaValidationMode.Compatible, 0, 4, true)]
        public async Task ImplicitT35StillRejectsUnsupportedIdsAndDuplicateEntries(string docType, string codec,
            MediaValidationMode mode, int maximumId, int id, bool duplicate)
        {
            byte[] entry = BlockMore(id, [0xb5, 0, 0x3c, 0, 1, 4]);
            byte[] additions = duplicate ? [.. entry, .. entry] : entry;
            byte[] document = VpxDocument(docType, codec, maximumId, additions);
            List<string> warnings = [];
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(document);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator,
                new() { ValidationMode = mode, WarningHandler = warnings.Add }))
            {
                long allocated = allocator.AllocatedBytes;
                InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPacketAsync().AsTask());
                Assert.Contains("Matroska BlockAddID", error.Message, StringComparison.Ordinal);
                Assert.Equal(allocated, allocator.AllocatedBytes);
                await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPacketAsync().AsTask());
                Assert.Equal(allocated, allocator.AllocatedBytes);
                Assert.Empty(warnings);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static byte[] BlockMore(int id, byte[] payload) =>
            Field(0xA6, [.. Unsigned(0xEE, (ulong)id), .. Field(0xA5, payload)]);

        private static byte[] VpxDocument(string docType, string codec, int maximumId, byte[] additions)
        {
            byte[] maximum = maximumId == 0 ? [] : Unsigned(0x55EE, (ulong)maximumId);
            byte[] track = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 1), .. Unsigned(0x83, 1),
                .. Field(0x86, Encoding.ASCII.GetBytes(codec)), .. maximum,
                .. Field(0xE0, [.. Unsigned(0xB0, 128), .. Unsigned(0xBA, 80)])]);
            byte[] frame = codec switch
            {
                "V_VP8" => [0x51, 0, 0, 0, 0],
                "V_VP9" => [0xaa],
                _ => throw new ArgumentOutOfRangeException(nameof(codec))
            };
            byte[] group = Field(0xA0, [.. Block(0xA1, flags: 0, payload: frame), .. Field(0x75A1, additions)]);
            return MatroskaReaderTestData.DocumentWithType(Encoding.ASCII.GetBytes(docType), Field(0x1549A966, InfoFields),
                Field(0x1654AE6B, track), Cluster(Unsigned(0xE7, 0), group));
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
