// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Text;
using Mediana.Containers;
using Mediana.Containers.Adts;
using Mediana.Containers.Flac;
using Mediana.Containers.Mp3;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Formats.Audio;
using Mediana.Formats.Metadata;
using Mediana.IO;

namespace Mediana.Tests
{
    public class AdtsMetadataTests
    {
        private static readonly byte[] Audio = Convert.FromHexString("FFF15080013FFC1122FFF05080017FFC12343344");
        private static readonly byte[] Artwork = [3, 2, 7, 9];

        [Theory]
        [InlineData(false, AdtsPacketFraming.TransportFrame)]
        [InlineData(true, AdtsPacketFraming.TransportFrame)]
        [InlineData(false, AdtsPacketFraming.RawAccessUnit)]
        [InlineData(true, AdtsPacketFraming.RawAccessUnit)]
        public async Task InterleavedTagsTravelWithOnlyTheFollowingFrame(bool indexed, AdtsPacketFraming framing)
        {
            byte[] leading = Mp3TestInput.Tag(3, Mp3TestInput.MetadataFrame("TIT2", [0, .. "Title"u8], 3));
            byte[] text = Mp3TestInput.MetadataFrame("TIT2", [0, 0xff, 0xe1], 3);
            byte[] first = Mp3TestInput.Tag(3, [.. text[..^1], 0, text[^1]], 0x80);
            byte[] second = Mp3TestInput.Tag(4, Mp3TestInput.MetadataFrame("APIC", Mp3TestInput.Picture(Artwork)), 0x10);
            byte[] timed = [.. first, .. second];
            byte[] file = [.. leading, .. Audio[..9], .. timed, .. Audio[9..], .. Audio[..9]];
            MediaBufferAllocator allocator = new(65536);
            await using IByteSource source = indexed ? new TrackingRandomAccessSource(file, maxRead: 2) : new ShortReadSource(file);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AdtsReaderFactory(new() { PacketFraming = framing })).Build();
            MediaPacket retained;
            await using (ContainerSession session = await engine.OpenContainerAsync(source, allocator, new()))
            {
                if (indexed)
                {
                    using MediaPacket random = await session.ReadPacketAtAsync(0, 1);
                    AssertTimedPacket(random, timed, framing);
                }
                using MediaPacket? a = await session.ReadPacketAsync();
                using MediaPacket? b = await session.ReadPacketAsync();
                using MediaPacket? c = await session.ReadPacketAsync();
                Assert.NotNull(a);
                Assert.NotNull(b);
                Assert.NotNull(c);
                Assert.Equal(0, a.SideDataCount);
                Assert.Equal(0, c.SideDataCount);
                Assert.Equal(2048, c.PresentationTime!.Value.Value);
                Assert.Null(await session.ReadPacketAsync());
                Assert.Equal("Title", Assert.Single(Assert.Single(session.Info.Tags!).Values));
                Assert.Empty(session.Pictures!);
                retained = b.Retain();
            }
            using (retained)
            {
                AssertTimedPacket(retained, timed, framing);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void AssertTimedPacket(MediaPacket packet, byte[] timed, AdtsPacketFraming framing)
        {
            Assert.Equal(1024, packet.PresentationTime!.Value.Value);
            Assert.True(packet.TryGetSideData(TimedId3.SideDataKind, out MediaPacketSideDataView tags));
            Assert.Equal(timed, tags.Data.ToArray());
            if (framing == AdtsPacketFraming.RawAccessUnit)
            {
                Assert.True(packet.TryGetSideData(AdtsPacketProtection.SideDataKind, out MediaPacketSideDataView crc));
                Assert.Equal(Audio[9..18], crc.Data.ToArray());
                Assert.Equal(Audio[18..], packet.Data.ToArray());
            }
            else
            {
                Assert.Equal(1, packet.SideDataCount);
                Assert.Equal(Audio[9..], packet.Data.ToArray());
            }
        }

        [Fact]
        public async Task IndexedPayloadRangesSkipTimedTagsAndPreserveTheCursor()
        {
            byte[] tags = Mp3TestInput.Tag(4, Mp3TestInput.MetadataFrame("TIT2", [3, .. "Interlude"u8]));
            byte[] file = [.. Audio[..9], .. tags, .. Audio[9..]];
            MediaBufferAllocator allocator = new(65536);
            await using TrackingRandomAccessSource source = new(file);
            await using AdtsIndexedReader reader = await AdtsIndexedReader.OpenAsync(source, allocator);
            source.Reads.Clear();
            Assert.Equal(11, await reader.GetPacketSizeAsync(0, 1));
            Assert.Empty(source.Reads);
            byte[] range = new byte[2];
            Assert.Equal(2, await reader.ReadPacketRangeAtAsync(0, 1, 9, range));
            Assert.Equal(Audio[18..], range);
            Assert.Equal((18L + tags.Length, 2), Assert.Single(source.Reads));
            using MediaPacket? first = await reader.ReadPacketAsync();
            Assert.Equal(Audio[..9], first!.Data.ToArray());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task InterleavedTagsShareBudgetsAndRejectCorruptFooters(bool indexed)
        {
            byte[] cover = Mp3TestInput.Tag(4, Mp3TestInput.MetadataFrame("APIC", Mp3TestInput.Picture(Artwork)), 0x10);
            byte[] file = [.. cover, .. Audio[..9], .. cover, .. Audio, .. cover, .. Audio, .. "TAG"u8, .. new byte[125]];
            int bytes = 3 * cover.Length + 128;
            await ReadAllAsync(file, indexed, bytes, 3, 3);
            await Assert.ThrowsAsync<NotSupportedException>(() => ReadAllAsync(file, indexed, bytes - 1));
            await Assert.ThrowsAsync<NotSupportedException>(() => ReadAllAsync(file, indexed, bytes, 2, 3));
            await Assert.ThrowsAsync<NotSupportedException>(() => ReadAllAsync(file, indexed, bytes, 3, 2));
            cover[^1] ^= 1;
            await Assert.ThrowsAsync<InvalidDataException>(() => ReadAllAsync([.. Audio, .. cover, .. Audio], indexed, bytes));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task TagsSurviveDetectionAndDoNotAffectPacketsOrClock(bool indexed)
        {
            byte[] first = Mp3TestInput.Tag(3, Mp3TestInput.MetadataFrame("TIT2", [0, .. "Title"u8], 3));
            byte[] second = Mp3TestInput.Tag(4, [.. Mp3TestInput.MetadataFrame("TPE1", [3, .. "Исполнитель"u8]),
                .. Mp3TestInput.MetadataFrame("APIC", Mp3TestInput.Picture(Artwork))], 0x10);
            byte[] file = [.. first, .. second, .. Audio, .. "TAGAlbum track"u8, .. new byte[114]];
            MediaBufferAllocator allocator = new(65536);
            await using IByteSource source = indexed ? new TrackingRandomAccessSource(file, maxRead: 2) : new ShortReadSource(file);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp3ReaderFactory())
                .AddContainer(new FlacReaderFactory()).AddContainer(new AdtsReaderFactory()).Build();
            MediaBuffer cover;
            await using (ContainerSession session = await engine.OpenContainerAsync(source, allocator, new()))
            {
                Assert.Equal("adts", session.Info.FormatId);
                Assert.Contains(session.Info.Tags!, tag => tag.Name == "TIT2" && tag.Values.Single() == "Title");
                Assert.Contains(session.Info.Tags!, tag => tag.Name == "TPE1" && tag.Values.Single() == "Исполнитель");
                Assert.Equal(indexed, session.Info.Tags!.Any(tag => tag.Namespace == "id3v1"));
                Assert.Equal(Artwork.Length, Assert.Single(session.Pictures!).ByteLength);
                byte[] prefix = new byte[2];
                Assert.Equal(2, await session.ReadPicturePrefixAsync(0, prefix));
                Assert.Equal(Artwork[..2], prefix);
                cover = await session.ReadPictureAsync(0);
                using MediaPacket? a = await session.ReadPacketAsync();
                using MediaPacket? b = await session.ReadPacketAsync();
                Assert.NotNull(a);
                Assert.NotNull(b);
                Assert.Equal(Audio[..9], a.Data.ToArray());
                Assert.Equal(Audio[9..], b.Data.ToArray());
                Assert.Equal(0, a.PresentationTime!.Value.Value);
                Assert.Equal(1024, b.PresentationTime!.Value.Value);
                Assert.Null(await session.ReadPacketAsync());
                Assert.Null(await session.ReadPacketAsync());
                Assert.Contains(session.Info.Tags!, tag => tag.Namespace == "id3v1" && tag.Values.Single() == "Album track");
            }
            using (cover)
            {
                Assert.Equal(Artwork, cover.Memory.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task TrailerMustBeTerminalAndFitTheRemainingBudget(bool indexed)
        {
            byte[] leading = Mp3TestInput.Tag(4, Mp3TestInput.MetadataFrame("APIC", Mp3TestInput.Picture(Artwork)));
            byte[] file = [.. leading, .. Audio, .. "TAG"u8, .. new byte[125]];
            await Assert.ThrowsAsync<NotSupportedException>(() => ReadAllAsync(file, indexed, leading.Length + 127));
            await Assert.ThrowsAsync<InvalidDataException>(() => ReadAllAsync([.. file, 0], indexed, int.MaxValue));
            await ReadAllAsync(file, indexed, leading.Length + 128);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ApeTextFollowsAudioWithoutChangingItsPackets(bool indexed)
        {
            byte[] ape = ApeTrailer(ApeItem("replaygain_track_gain", "-2.25 dB"u8),
                ApeItem("Artist", "First\0Второй"u8), ApeItem("Reference", "https://example.org/"u8, 4));
            byte[] file = [.. Audio, .. ape];
            MediaBufferAllocator allocator = new(65536);
            await using IByteSource source = indexed ? new TrackingRandomAccessSource(file, maxRead: 2) : new ShortReadSource(file);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AdtsReaderFactory()).Build();
            await using (ContainerSession session = await engine.OpenContainerAsync(source, allocator, new()))
            {
                Assert.Equal(indexed, session.Info.Tags?.Any(tag => tag.Namespace == "apev2") is true);
                using MediaPacket? first = await session.ReadPacketAsync();
                using MediaPacket? second = await session.ReadPacketAsync();
                Assert.Equal(Audio[..9], first!.Data.ToArray());
                Assert.Equal(Audio[9..], second!.Data.ToArray());
                Assert.Equal(1024, second.PresentationTime!.Value.Value);
                Assert.Null(await session.ReadPacketAsync());
                Assert.Null(await session.ReadPacketAsync());
                IReadOnlyList<MediaTag> tags = session.Info.Tags!;
                Assert.Equal(3, tags.Count);
                Assert.All(tags, tag => Assert.Equal("apev2", tag.Namespace));
                Assert.Equal("replaygain_track_gain", tags[0].Name);
                Assert.Equal("-2.25 dB", Assert.Single(tags[0].Values));
                Assert.Equal(["First", "Второй"], tags[1].Values);
                Assert.Equal("https://example.org/", Assert.Single(tags[2].Values));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ApeItemsShareTagBudgetsAndStreamPastBinaryValues(bool indexed)
        {
            byte[] leading = Mp3TestInput.Tag(4, Mp3TestInput.MetadataFrame("TIT2", [3, .. "Title"u8]));
            string value = new('A', 5120);
            byte[] ape = ApeTrailer(ApeItem("Cover Art (Front)", new byte[70000], 2),
                ApeItem("Long", Encoding.UTF8.GetBytes(value)), ApeItem("Other", Encoding.UTF8.GetBytes(value)));
            byte[] file = [.. leading, .. Audio, .. ape, .. "TAGAlbum track"u8, .. new byte[114]];
            int bytes = file.Length - Audio.Length;
            IReadOnlyList<MediaTag> tags = await ReadAllAsync(file, indexed, bytes, 4, text: value.Length);
            Assert.Equal(["Title", value, value, "Album track", "0"], tags.Select(tag => tag.Values.Single()));
            await Assert.ThrowsAsync<NotSupportedException>(() => ReadAllAsync(file, indexed, bytes - 1));
            await Assert.ThrowsAsync<NotSupportedException>(() => ReadAllAsync(file, indexed, bytes, 3));
            await Assert.ThrowsAsync<NotSupportedException>(() => ReadAllAsync(file, indexed, bytes, text: value.Length - 1));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RejectInconsistentApeTrailers(bool indexed)
        {
            byte[] item = ApeItem("Title", "Audio"u8);
            byte[] good = ApeTrailer(item);
            byte[] badFooter = good.ToArray();
            badFooter[^16] ^= 1;
            byte[] oversized = item.ToArray();
            oversized[0]++;
            byte[] wrongCount = good.ToArray();
            wrongCount[16] = 0;
            wrongCount[^16] = 0;
            foreach (byte[] trailer in new byte[][]
            {
                good[..^1], [.. good, .. Audio], badFooter, wrongCount, ApeTrailer(oversized),
                ApeTrailer(item, ApeItem("title", "Duplicate"u8)), ApeTrailer(ApeItem("Key", [0xff])),
                ApeTrailer(ApeItem("ID3", "Reserved"u8)), ApeTrailer(ApeItem("Title", "Unknown"u8, 6))
            })
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => ReadAllAsync([.. Audio, .. trailer], indexed, int.MaxValue));
            }
        }

        private static byte[] ApeItem(string key, ReadOnlySpan<byte> value, byte flags = 0)
        {
            byte[] prefix = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(prefix, value.Length);
            prefix[4] = flags;
            return [.. prefix, .. Encoding.ASCII.GetBytes(key), 0, .. value];
        }

        private static byte[] ApeTrailer(params byte[][] items)
        {
            byte[] data = [.. items.SelectMany(item => item)];
            byte[] header = [.. "APETAGEX"u8, .. new byte[24]];
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), 2000);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), data.Length + 32);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), items.Length);
            header[23] = 0xa0;
            byte[] footer = header.ToArray();
            footer[23] = 0x80;
            return [.. header, .. data, .. footer];
        }

        private static async Task<IReadOnlyList<MediaTag>> ReadAllAsync(byte[] file, bool indexed, int maximum, int frames = int.MaxValue,
            int pictures = int.MaxValue, int text = int.MaxValue)
        {
            MediaBufferAllocator allocator = new(65536);
            await using IByteSource source = indexed ? new TrackingRandomAccessSource(file, maxRead: 2) : new ShortReadSource(file);
            AdtsReaderFactory factory = new(new() { MaxMetadataBytes = maximum, MaxMetadataFrames = frames, MaxPictures = pictures, MaxTextBytes = text });
            try
            {
                await using IContainerReader reader = await factory.OpenAsync(source, allocator);
                while (await reader.ReadPacketAsync() is MediaPacket packet)
                {
                    packet.Dispose();
                }
                return reader.Info.Tags ?? [];
            }
            finally
            {
                Assert.Equal(0, allocator.AllocatedBytes);
            }
        }
    }
}
