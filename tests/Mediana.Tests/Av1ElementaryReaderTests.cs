// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Av1;
using Mediana.Containers;
using Mediana.Containers.Av1;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Tests
{
    public class Av1ElementaryReaderTests
    {
        internal static ReadOnlySpan<byte> AnnexBBlackPicture =>
        [
            0x95, 0x80, 0x80, 0x00, 0x14,
            0x01, 0x10,
            0x07, 0x0A, 0x05, 0x18, 0x0C, 0xFF, 0xE0, 0x44,
            0x09, 0x30, 0x10, 0x00, 0x00, 0x55, 0xC6, 0xA1, 0xC1, 0xE4
        ];
        private static ReadOnlySpan<byte> ObuBlackPicture =>
            [0x12, 0x00, 0x0A, 0x05, 0x18, 0x0C, 0xFF, 0xE0, 0x44, 0x32, 0x08, 0x10, 0x00, 0x00, 0x55, 0xC6, 0xA1, 0xC1, 0xE4];

        [Fact]
        public async Task SelectsOnlyTheDecoderWhoseOperatingPointExists()
        {
            Av1DecoderFactory unsupported = new(new() { OperatingPointIndex = 1 });
            ObservedVideoDecoderFactory selected = new(new Av1DecoderFactory(), "av1.point.zero");
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Av1ObuReaderFactory())
                .AddVideoDecoder(unsupported)
                .AddVideoDecoder(selected)
                .Build();
            await using ShortReadSource source = new(ObuBlackPicture.ToArray());
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                Assert.True(selected.Allocator?.IsWithin(allocator));
                string reason = Assert.IsType<string>(unsupported.GetUnsupportedReason(session.Stream));
                Assert.Equal(reason, Assert.Throws<NotSupportedException>(() => unsupported.Create(session.Stream, allocator)).Message);
                Assert.Equal(reason, Assert.Throws<NotSupportedException>(() => unsupported.CreateRandomAccessInspector(session.Stream)).Message);
                using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Equal(16, frame.Format.Width);
                Assert.Null(await session.ReadFrameAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void UnknownInBandSelectionIsDeferredButMalformedConfigurationIsRejected()
        {
            Av1DecoderFactory factory = new(new() { OperatingPointIndex = 1 });
            EncodedStreamInfo inBand = new(0, MediaKind.Video, "av1", StreamFormats.Av1InBand, new(1, 25));
            Assert.Null(factory.GetUnsupportedReason(inBand));
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(inBand, new(1024 * 1024));
            EncodedStreamInfo invalid = new(0, MediaKind.Video, "av1", StreamFormats.Av1Elementary, new(1, 25), [0x18]);
            Assert.Throws<InvalidDataException>(() => factory.GetUnsupportedReason(invalid));
            Assert.Throws<InvalidDataException>(() => factory.Create(invalid, new(1024 * 1024)));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ForwardOnlySourceDecodesEachTemporalUnitWithoutContainerTiming(bool annexB)
        {
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Av1AnnexBReaderFactory())
                .AddContainer(new Av1ObuReaderFactory())
                .AddVideoDecoder(new Av1DecoderFactory())
                .Build();
            ReadOnlySpan<byte> picture = annexB ? AnnexBBlackPicture : ObuBlackPicture;
            byte[] input = [.. picture, .. picture];
            await using ShortReadSource source = new(input);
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

        [Theory]
        [InlineData(true, 15)]
        [InlineData(false, 9)]
        public async Task PublishesSizedObusAndRejectsTruncatedFollowingUnit(bool annexB, int openingBytes)
        {
            IContainerReaderFactory factory = annexB ? new Av1AnnexBReaderFactory() : new Av1ObuReaderFactory();
            ReadOnlySpan<byte> picture = annexB ? AnnexBBlackPicture : ObuBlackPicture;
            Assert.True(factory.CanRead(picture[..openingBytes]));
            Assert.False(factory.CanRead(picture[..(openingBytes - 1)]));
            byte[] input = [.. picture, .. picture[..^1]];
            await using ShortReadSource source = new(input);
            MediaBufferAllocator allocator = new(64 * 1024);
            await using (IContainerReader reader = await factory.OpenAsync(source, allocator))
            {
                Assert.Equal(StreamFormats.Av1Elementary, Assert.Single(reader.Streams).Format);
                using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.True(packet.Data.Span.SequenceEqual(ObuBlackPicture));
                await Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }

        [Fact]
        public async Task ObuLargerThanStagingBufferKeepsTheFollowingDelimiter()
        {
            byte[] padding = new byte[32768];
            byte[] firstUnit = [.. ObuBlackPicture, 0x7A, 0x80, 0x80, 0x02, .. padding];
            await using ShortReadSource source = new([.. firstUnit, .. ObuBlackPicture]);
            MediaBufferAllocator allocator = new(128 * 1024);
            await using (IContainerReader reader = await new Av1ObuReaderFactory().OpenAsync(source, allocator))
            {
                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                using MediaPacket second = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.True(first.Data.Span.SequenceEqual(firstUnit));
                Assert.True(second.Data.Span.SequenceEqual(ObuBlackPicture));
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AnnexBRestartsAtFrameUnitWithDelimiterAndSequence(bool readRemaining)
        {
            ReadOnlySpan<byte> frame = AnnexBBlackPicture[4..];
            byte[] input = [(byte)(3 * frame.Length), .. frame, .. frame, .. frame, .. AnnexBBlackPicture];
            MediaBufferAllocator allocator = new(64 * 1024);
            await using (ShortReadSource strictSource = new(input))
            {
                await Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await new Av1AnnexBReaderFactory().OpenAsync(strictSource, allocator));
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            List<string> warnings = [];
            Av1AnnexBReaderFactory factory = new(new()
            {
                ValidationMode = MediaValidationMode.Compatible,
                WarningHandler = warnings.Add
            });
            Assert.True(factory.CanRead(input));
            await using ShortReadSource source = new(input);
            await using (IContainerReader reader = await factory.OpenAsync(source, allocator))
            {
                int count = readRemaining ? 4 : 1;
                for (int index = 0; index < count; index++)
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                    Assert.True(packet.Data.Span.SequenceEqual(ObuBlackPicture));
                }
                if (readRemaining) { Assert.Null(await reader.ReadPacketAsync()); }
            }
            Assert.Single(warnings);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CompatibleAnnexBRejectsAdditionalDelimiterWithoutUnambiguousBoundary(bool startsFrameUnit)
        {
            ReadOnlySpan<byte> payload = AnnexBBlackPicture[5..];
            byte[] input = startsFrameUnit
                ? [(byte)(payload.Length + 4), (byte)payload.Length, .. payload, 2, 1, 0x10]
                : [(byte)(2 * payload.Length + 1), (byte)(2 * payload.Length), .. payload, .. payload];
            List<string> warnings = [];
            Av1AnnexBReaderFactory factory = new(new()
            {
                ValidationMode = MediaValidationMode.Compatible,
                WarningHandler = warnings.Add
            });
            await using ShortReadSource source = new(input);
            MediaBufferAllocator allocator = new(64 * 1024);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await factory.OpenAsync(source, allocator));
            Assert.Empty(warnings);
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
