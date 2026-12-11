// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Av1;
using Mediana.Containers;
using Mediana.Containers.Ivf;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.IO;

namespace Mediana.Tests
{
    public class IvfReaderTests
    {
        [Theory]
        [InlineData("VP80", "vp8")]
        [InlineData("VP90", "vp9")]
        [InlineData("AV01", "av1")]
        public async Task ReadsFramesAndExactTimestampsFromShortReads(string fourCc, string codec)
        {
            byte[] data = CreateInput(fourCc);
            await using ShortReadSource source = new(data);
            MediaBufferAllocator allocator = new(32);
            IContainerReader reader = await new IvfReaderFactory().OpenAsync(source, allocator);
            await using (reader)
            {
                EncodedStreamInfo stream = Assert.Single(reader.Streams);
                TimeBase clock = new(1001, 30000);
                Assert.Equal("ivf", reader.Info.FormatId);
                Assert.Equal(codec, stream.CodecId);
                Assert.Equal(clock, stream.TimeBase);
                Assert.Equal(VideoDisplayMatrix.Identity, stream.DisplayMatrix);
                Assert.Equal(codec switch
                {
                    "vp8" => StreamFormats.Vp8,
                    "vp9" => StreamFormats.Vp9,
                    "av1" => StreamFormats.Av1InBand,
                    _ => throw new ArgumentOutOfRangeException(nameof(codec))
                }, stream.Format);

                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                using MediaPacket second = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(new byte[] { 1, 2, 3 }, first.Data.ToArray());
                Assert.Equal(new byte[] { 4, 5, 6 }, second.Data.ToArray());
                Assert.Equal(new MediaTimestamp(-2, clock), first.PresentationTime);
                Assert.Equal(new MediaTimestamp(19, clock), second.PresentationTime);
                Assert.Null(first.DecodeTime);
                Assert.Null(first.Duration);
                Assert.Null(first.IsKeyFrame);
                Assert.Null(await reader.ReadPacketAsync());
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.False(source.IsDisposed);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task DecodesAv1WithItsSequenceHeaderInTheFirstPacket()
        {
            byte[] encoded = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Av1", "yuvNoise32.obu"));
            byte[] bytes = new byte[44 + encoded.Length];
            WriteHeader(bytes, "AV01", 32, 32, 1);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(32), (uint)encoded.Length);
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(36), 30);
            encoded.CopyTo(bytes, 44);
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new IvfReaderFactory())
                .AddVideoDecoder(new Av1DecoderFactory())
                .Build();
            await using ShortReadSource source = new(bytes);
            await using VideoSession session = await engine.OpenVideoAsync(source);

            using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            Assert.Equal(32, frame.Format.Width);
            Assert.Equal(32, frame.Format.Height);
            Assert.Equal(new MediaTimestamp(30, new(1001, 30000)), frame.Timestamp);
            Assert.Null(frame.Duration);
            Assert.Null(await session.ReadFrameAsync());
        }

        [Fact]
        public async Task OpensWithoutReadingAnyFramePayload()
        {
            using MemoryStream stream = new(CreateInput("AV01"));
            await using StreamByteSource source = new(stream, leaveOpen: true);
            await using IContainerReader reader = await new IvfReaderFactory().OpenAsync(source, new(32));

            Assert.Equal(32, stream.Position);
            Assert.Equal(3840, reader.Info.Metadata.Properties[0].Values[0].AsInteger());
            Assert.Equal(2160, reader.Info.Metadata.Properties[1].Values[0].AsInteger());
            Assert.Equal(123u, reader.Info.Metadata.Properties[2].Values[0].AsUnsignedInteger());
            Assert.Null(reader.Info.DeclaredDuration);
        }

        [Theory]
        [InlineData(43)]
        [InlineData(45)]
        public async Task TruncatedPacketFaultsReaderAndReleasesBuffer(int length)
        {
            await using ShortReadSource source = new(CreateInput("VP90")[..length]);
            MediaBufferAllocator allocator = new(32);
            await using IContainerReader reader = await new IvfReaderFactory().OpenAsync(source, allocator);

            await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPacketAsync().AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
            await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadPacketAsync().AsTask());
        }

        private static byte[] CreateInput(string fourCc)
        {
            byte[] bytes = new byte[62];
            WriteHeader(bytes, fourCc, 3840, 2160, 123);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(32), 3);
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(36), -2);
            new byte[] { 1, 2, 3 }.CopyTo(bytes, 44);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(47), 3);
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(51), 19);
            new byte[] { 4, 5, 6 }.CopyTo(bytes, 59);
            return bytes;
        }

        private static void WriteHeader(Span<byte> bytes, string fourCc, ushort width, ushort height, uint count)
        {
            "DKIF"u8.CopyTo(bytes);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes[6..], 32);
            System.Text.Encoding.ASCII.GetBytes(fourCc.AsSpan(), bytes.Slice(8, 4));
            BinaryPrimitives.WriteUInt16LittleEndian(bytes[12..], width);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes[14..], height);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[16..], 30000);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[20..], 1001);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[24..], count);
        }
    }
}
