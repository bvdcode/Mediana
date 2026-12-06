// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Av1;
using Mediana.Containers.Av1;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Tests
{
    public class Av1AnnexBReaderTests
    {
        private static ReadOnlySpan<byte> BlackPicture =>
        [
            0x95, 0x80, 0x80, 0x00, 0x14,
            0x01, 0x10,
            0x07, 0x0A, 0x05, 0x18, 0x0C, 0xFF, 0xE0, 0x44,
            0x09, 0x30, 0x10, 0x00, 0x00, 0x55, 0xC6, 0xA1, 0xC1, 0xE4
        ];

        [Fact]
        public async Task ForwardOnlySourceDecodesEachTemporalUnitWithoutContainerTiming()
        {
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Av1AnnexBReaderFactory())
                .AddVideoDecoder(new Av1DecoderFactory())
                .Build();
            byte[] annexB = [.. BlackPicture, .. BlackPicture];
            await using ShortReadSource source = new(annexB);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                for (int index = 0; index < 2; index++)
                {
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                    Assert.Equal(16, frame.Format.Width);
                    Assert.Equal(16, frame.Format.Height);
                    Assert.Null(frame.Timestamp);
                    Assert.Null(frame.Duration);
                    Assert.Single(frame.Planes);
                    for (int row = 0; row < frame.Format.Height; row++)
                    {
                        Assert.False(frame.GetRow(0, row).ContainsAnyExcept((byte)0));
                    }
                }
                Assert.Null(await session.ReadFrameAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }

        [Fact]
        public async Task PublishesSizedObusAndRejectsTruncatedFollowingUnit()
        {
            Av1AnnexBReaderFactory factory = new();
            Assert.True(factory.CanRead(BlackPicture[..15]));
            Assert.False(factory.CanRead(BlackPicture[..12]));
            byte[] input = [.. BlackPicture, .. BlackPicture[..^1]];
            await using ShortReadSource source = new(input);
            MediaBufferAllocator allocator = new(64 * 1024);
            await using (Mediana.Containers.IContainerReader reader = await factory.OpenAsync(source, allocator))
            {
                Assert.Equal(StreamFormats.Av1Elementary, Assert.Single(reader.Streams).Format);
                using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(Convert.FromHexString("12000A05180CFFE044320810000055C6A1C1E4"), packet.Data.ToArray());
                await Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }
    }
}
