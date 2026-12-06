// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Codecs.Jpeg;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Tests
{
    public class Avi1MjpegTests
    {
        private const int Width = 32;
        private const int FieldHeight = 8;
        private const int RowBytes = Width * 4;

        [Theory]
        [InlineData(false, VideoScanMode.BottomFieldFirst)]
        [InlineData(true, VideoScanMode.BottomFieldFirst)]
        [InlineData(false, VideoScanMode.TopFieldFirst)]
        public async Task AbbreviatedFieldsUseSharedTablesAndWriteTheirOwnRows(bool legacy, VideoScanMode scan)
        {
            byte[] first = await EncodeFieldAsync(200, 40, 60);
            byte[] second = await EncodeFieldAsync(30, 80, 200);
            byte[] firstField = BuildAvi1(first, 1, legacy);
            byte[] secondField = BuildAvi1(second, 2, legacy);
            using MediaPacket packet = CreatePacket([.. firstField, .. secondField]);
            EncodedStreamInfo stream = CreateStream(scan == VideoScanMode.TopFieldFirst
                ? new(Width, 2 * FieldHeight, VideoPixelFormat.Rgba32, null, null, null, scan)
                : null);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(
                new MjpegStreamMetadataReader().ReadPacketPrefix(stream, firstField.AsSpan(0, firstField.Length - 4)));
            VideoStreamConfiguration configuration = Assert.Single(metadata.Configurations);
            Assert.Equal(Width, configuration.Width);
            Assert.Equal(2 * FieldHeight, configuration.Height);
            Assert.False(configuration.IsProgressive);

            MjpegDecoderFactory factory = new();
            Assert.True(factory.CreateRandomAccessInspector(stream).IsRandomAccess(packet));
            MediaBufferAllocator allocator = new(1024 * 1024);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(stream, allocator);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
            using VideoFrame frame = decoder.Receive().Value;
            Assert.Equal(scan, frame.Format.ScanMode);
            Assert.Equal(packet.PresentationTime, frame.Timestamp);
            Assert.Equal(packet.Duration, frame.Duration);
            Assert.Equal(2 * FieldHeight * RowBytes, allocator.AllocatedBytes);
            byte[] expectedFirst = DecodeField(first);
            byte[] expectedSecond = DecodeField(second);
            int firstRow = scan == VideoScanMode.TopFieldFirst ? 0 : 1;
            for (int row = 0; row < FieldHeight; row++)
            {
                Assert.True(expectedFirst.AsSpan(row * RowBytes, RowBytes).SequenceEqual(frame.GetRow(0, row * 2 + firstRow)));
                Assert.True(expectedSecond.AsSpan(row * RowBytes, RowBytes).SequenceEqual(frame.GetRow(0, row * 2 + 1 - firstRow)));
            }
            frame.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task CompleteAvi1FrameAndFieldPairRespectPacketBoundariesAndPixelBudget()
        {
            byte[] image = await EncodeFieldAsync(20, 70, 180);
            byte[] first = BuildAvi1(image, 1, legacy: false);
            byte[] second = BuildAvi1(image, 2, legacy: false);
            using MediaPacket full = CreatePacket(BuildAvi1(image, 0, legacy: false));
            MediaBufferAllocator allocator = new(1024 * 1024);
            EncodedStreamInfo stream = CreateStream(null);
            MjpegDecoderFactory factory = new(new() { MaximumPixels = Width * FieldHeight });
            using IMediaCodec<MediaPacket, VideoFrame> limited = factory.Create(stream, allocator);
            Assert.Equal(CodecInputStatus.Accepted, limited.TrySend(full));
            using (VideoFrame frame = limited.Receive().Value)
            {
                Assert.Equal(VideoScanMode.Progressive, frame.Format.ScanMode);
                Assert.Equal(DecodeField(image), frame.Data.ToArray());
            }
            using MediaPacket pair = CreatePacket([.. first, .. second]);
            Assert.Throws<InvalidDataException>(() => limited.TrySend(pair));
            Assert.Equal(0, allocator.AllocatedBytes);

            MjpegDecoderFactory unrestricted = new();
            using IMediaCodec<MediaPacket, VideoFrame> decoder = unrestricted.Create(stream, allocator);
            second[^1] = 0;
            using MediaPacket invalidPadding = CreatePacket([.. first, .. second]);
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(invalidPadding));
            Assert.Throws<InvalidDataException>(() => unrestricted.CreateRandomAccessInspector(stream).IsRandomAccess(invalidPadding));
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Throws<InvalidDataException>(() => JpegDecoder.DecodeComponents(full.Data, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task<byte[]> EncodeFieldAsync(byte red, byte green, byte blue)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            VideoFormat format = new(Width, FieldHeight, VideoPixelFormat.Rgba32, VideoColorInfo.Srgb, new(1, 1));
            using WritableMediaBuffer writable = allocator.Allocate(RowBytes * FieldHeight);
            for (int offset = 0; offset < writable.Span.Length; offset += 4)
            {
                writable.Span[offset] = red;
                writable.Span[offset + 1] = green;
                writable.Span[offset + 2] = blue;
                writable.Span[offset + 3] = 255;
            }
            using MediaBuffer pixels = writable.Publish();
            using VideoFrame frame = new(format, pixels, format.CreateTightLayout());
            using MemoryStream encoded = new();
            await JpegEncoder.EncodeAsync(frame, encoded, allocator, new() { ChromaSampling = VideoChromaSampling.Sampling422 });
            return encoded.ToArray();
        }

        private static byte[] DecodeField(byte[] bytes)
        {
            using JpegImage image = JpegDecoder.DecodeComponents(bytes, new(1024 * 1024));
            byte[] rgba = new byte[RowBytes * FieldHeight];
            image.WriteRgbaTo(rgba, JpegColorSpace.YCbCr);
            return rgba;
        }

        private static byte[] BuildAvi1(byte[] jpeg, byte position, bool legacy)
        {
            using MemoryStream encoded = new();
            int markerLength = legacy ? 14 : 16;
            Span<byte> header = stackalloc byte[4 + markerLength];
            header.Clear();
            jpeg.AsSpan(0, 2).CopyTo(header);
            header[2] = 255;
            header[3] = 224;
            BinaryPrimitives.WriteUInt16BigEndian(header[4..], (ushort)markerLength);
            "AVI1"u8.CopyTo(header[6..]);
            header[10] = position;
            encoded.Write(header);
            encoded.Write([255, 221, 0, 4, 0, 0]);
            int offset = 2;
            while (jpeg[offset + 1] != 218)
            {
                int length = 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(offset + 2));
                if (jpeg[offset + 1] is not (196 or 224))
                {
                    encoded.Write(jpeg.AsSpan(offset, length));
                }
                offset += length;
            }
            encoded.Write(jpeg.AsSpan(offset));
            int unpadded = checked((int)encoded.Length);
            encoded.Write([255, 255]);
            byte[] bytes = encoded.ToArray();
            if (!legacy)
            {
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(12), bytes.Length);
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), unpadded);
            }
            return bytes;
        }

        private static EncodedStreamInfo CreateStream(VideoFormat? format) => new(0, MediaKind.Video, "mjpeg", StreamFormats.Mjpeg, new(1, 30))
        {
            VideoFormat = format
        };

        private static MediaPacket CreatePacket(byte[] bytes)
        {
            MediaBufferAllocator allocator = new(bytes.Length);
            using WritableMediaBuffer writable = allocator.Allocate(bytes.Length);
            bytes.CopyTo(writable.Span);
            using MediaBuffer buffer = writable.Publish();
            return new(0, buffer, new(6, new(1, 30)), new(6, new(1, 30)), new(2, new(1, 30)));
        }
    }
}
