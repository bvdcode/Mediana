// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.Adts;
using Mediana.Containers.Flac;
using Mediana.Containers.Mp3;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Tests
{
    public class AdtsMetadataTests
    {
        private static readonly byte[] Audio = Convert.FromHexString("FFF15080013FFC1122FFF05080017FFC12343344");
        private static readonly byte[] Artwork = [3, 2, 7, 9];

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

        private static async Task ReadAllAsync(byte[] file, bool indexed, int maximum)
        {
            MediaBufferAllocator allocator = new(65536);
            await using IByteSource source = indexed ? new TrackingRandomAccessSource(file, maxRead: 2) : new ShortReadSource(file);
            AdtsReaderFactory factory = new(new() { MaxMetadataBytes = maximum });
            try
            {
                await using IContainerReader reader = await factory.OpenAsync(source, allocator);
                while (await reader.ReadPacketAsync() is MediaPacket packet)
                {
                    packet.Dispose();
                }
            }
            finally
            {
                Assert.Equal(0, allocator.AllocatedBytes);
            }
        }
    }
}
