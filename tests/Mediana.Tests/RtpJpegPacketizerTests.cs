// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Jpeg;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpJpegPacketizerTests
    {
        [Theory]
        [InlineData("rgb-s1-16x16", 0, 170)]
        [InlineData("rgb-s2-16x16", 1, 1200)]
        [InlineData("rgb-s2-7x9", 1, 153)]
        [InlineData("rgb-s1-7x9", 0, 176)]
        [InlineData("rgb-restarts", 65, 166)]
        public async Task ReassembledScanPreservesDimensionsSamplesAndTime(string name, int type, int mtu)
        {
            byte[] input = await Load(name);
            MediaBufferAllocator allocator = new(1 << 20);
            using (JpegImage expected = JpegDecoder.DecodeComponents(input, allocator))
            {
                RtpJpegPacketizer sender = new(input);
                Assert.Equal((expected.Width, expected.Height), (sender.Width, sender.Height));
                using RtpTrackReceiver receiver = CreateReceiver(allocator, sender.Width, sender.Height);
                receiver.SetOrigin(uint.MaxValue - 3599, ushort.MaxValue);
                RtpPacketWriter writer = new(26, 73, ushort.MaxValue);
                int offset = 0;
                bool last = false;
                byte[] buffer = new byte[mtu];
                while (writer.TryWriteVideo(ref sender, 0, buffer, out int written))
                {
                    Assert.False(last);
                    Assert.True(RtpPacket.TryParse(buffer.AsMemory(0, written), out RtpPacket packet));
                    Assert.Equal(0u, packet.Timestamp);
                    ReadOnlySpan<byte> bytes = packet.Payload.Span;
                    Assert.Equal(offset, BinaryPrimitives.ReadInt32BigEndian(bytes));
                    Assert.Equal(type, bytes[4]);
                    Assert.Equal(255, bytes[5]);
                    Assert.Equal((sender.Width + 7) / 8, bytes[6]);
                    Assert.Equal((sender.Height + 7) / 8, bytes[7]);
                    int start = 8;
                    if (type >= 64)
                    {
                        Assert.NotEqual(0, BinaryPrimitives.ReadUInt16BigEndian(bytes[8..]));
                        Assert.Equal(ushort.MaxValue, BinaryPrimitives.ReadUInt16BigEndian(bytes[10..]));
                        start += 4;
                    }
                    if (offset == 0)
                    {
                        Assert.Equal(128u, BinaryPrimitives.ReadUInt32BigEndian(bytes[start..]));
                        start += 132;
                    }
                    Assert.True(bytes.Length > start);
                    offset += bytes.Length - start;
                    Assert.True(receiver.Push(packet));
                    last = packet.Marker;
                    if (!last)
                    {
                        Assert.Null(receiver.Read());
                    }
                }
                Assert.True(last);
                using MediaPacket picture = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.True(picture.IsKeyFrame);
                Assert.Equal(new MediaTimestamp(3600, new(1, 90000)), picture.PresentationTime);
                using JpegImage result = JpegDecoder.DecodeComponents(picture.Data, allocator);
                Assert.Equal((expected.Width, expected.Height), (result.Width, result.Height));
                Assert.Equal(Pixels(expected), Pixels(result));
                Assert.Null(receiver.Read());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task IgnoresMetadataMarkersAndRecognizesAbbreviatedMotionJpeg()
        {
            byte[] input = await Load("rgb-s2-16x16");
            int tables = Find(input, 0xc4);
            int scan = Find(input, 0xda);
            byte[] abbreviated = [0xff, 0xd8, 0xff, 0xe1, 0, 8, 0xff, 0xda, 0xff, 0xd9, 0xff, 0xc0,
                .. input[2..tables], .. input[scan..], 0, 0xff];
            Assert.Equal(Payload(input), Payload(abbreviated));
        }

        [Fact]
        public async Task RejectsChangedHuffmanCodesMissingQuantizationAndTruncatedData()
        {
            byte[] input = await Load("rgb-s2-16x16");
            byte[] custom = input.ToArray();
            custom[Find(input, 0xc4) + 21] ^= 1;
            Assert.Throws<NotSupportedException>(() => Payload(custom));
            byte[] missing = input.ToArray();
            missing[Find(input, 0xc0) + 12] = 3;
            Assert.Throws<InvalidDataException>(() => Payload(missing));
            Assert.Throws<InvalidDataException>(() => Payload(input[..^1]));
            Assert.Throws<InvalidDataException>(() => Payload([.. input, .. input]));
            Assert.Throws<InvalidDataException>(() => Payload([0xff, 0xd8, 0xff, 0xdb, 0xff, 0xff]));
        }

        [Theory]
        [InlineData("progressive-rgb-s2-16x16")]
        [InlineData("rgb-s0-16x16")]
        [InlineData("rgb-s2-35x19")]
        [InlineData("multiscan-420")]
        [InlineData("l-s0-16x16")]
        public async Task RejectsCodingNotRepresentableByFixedTypes(string name)
        {
            byte[] input = await Load(name);
            Assert.Throws<NotSupportedException>(() => Payload(input));
        }

        [Fact]
        public async Task SelectsTheReferencedQuantizersAndPreservesMixedPrecision()
        {
            byte[] input = await Load("rgb-s2-16x16");
            int firstTable = Find(input, 0xdb);
            int frame = Find(input, 0xc0);
            byte[] baseline = Payload(input);
            byte[] high = new byte[128];
            for (int i = 0; i < 64; i++)
            {
                high[i * 2 + 1] = baseline[12 + i];
            }
            byte[] extended = [.. input[..firstTable], 255, 219, 0, 196, 3, .. baseline[76..140], 0x12, .. high, .. input[frame..]];
            int start = Find(extended, 0xc0);
            extended[start + 1] = 0xc1;
            extended[start + 12] = 2;
            extended[start + 15] = 3;
            extended[start + 18] = 3;
            byte[] payload = Payload(extended);
            Assert.Equal(new byte[] { 0, 1, 0, 192 }, payload[8..12]);
            Assert.Equal(high, payload[12..140]);
            Assert.Equal(baseline[76..], payload[140..]);
            MediaBufferAllocator allocator = new(1 << 20);
            using RtpTrackReceiver receiver = CreateReceiver(allocator, 16, 16);
            Assert.True(receiver.Push(new(26, true, 1, 0, 1, payload)));
            using MediaPacket media = Assert.IsType<MediaPacket>(receiver.Read());
            using JpegImage image = JpegDecoder.DecodeComponents(media.Data, allocator);
            using JpegImage original = JpegDecoder.DecodeComponents(input, allocator);
            Assert.Equal(Pixels(original), Pixels(image));
        }

        [Fact]
        public async Task HonorsTheUnsignedBlockCountAndRejectsOversizedPictures()
        {
            byte[] input = await Load("rgb-s2-16x16");
            int width = Find(input, 0xc0) + 7;
            BinaryPrimitives.WriteUInt16BigEndian(input.AsSpan(width), 2040);
            Assert.Equal(255, Payload(input)[6]);
            BinaryPrimitives.WriteUInt16BigEndian(input.AsSpan(width), 2041);
            Assert.Throws<NotSupportedException>(() => Payload(input));
        }

        [Fact]
        public async Task RequiresRoomForTheFirstScanByteBeforeAdvancingSequence()
        {
            byte[] input = await Load("rgb-s2-16x16");
            RtpPacketWriter writer = new(26, 1, 340);
            Assert.Throws<ArgumentException>(() =>
            {
                RtpJpegPacketizer sender = new(input);
                writer.TryWriteVideo(ref sender, 0, new byte[152], out _);
            });
            Assert.Equal(340, writer.NextSequence);
        }

        [Fact]
        public async Task DoesNotCropUsingAnUnrelatedSizeFromTheSession()
        {
            byte[] input = await Load("rgb-s2-16x16");
            MediaBufferAllocator allocator = new(1 << 20);
            using RtpTrackReceiver receiver = CreateReceiver(allocator, 13, 32);
            Assert.True(receiver.Push(new(26, true, 1, 0, 1, Payload(input))));
            using MediaPacket media = Assert.IsType<MediaPacket>(receiver.Read());
            using JpegImage image = JpegDecoder.DecodeComponents(media.Data, allocator);
            Assert.Equal((16, 16), (image.Width, image.Height));
        }

        [Fact]
        public async Task DetectsEarlyEndMarkersAcrossEveryByteAlignmentAndFragmentBoundary()
        {
            byte[] input = await Load("rgb-s2-16x16");
            int scan = Find(input, 0xda) + 14;
            byte[] picture = [.. input[..scan], .. new byte[512], 0xff, 0xd9];
            foreach (int capacity in new[] { 1, 31, 63, 64, 65, 127, 128, 129, 255 })
            {
                for (int i = 0; i <= capacity; i++)
                {
                    picture[scan + i] = 0xff;
                    picture[scan + i + 1] = 0xd9;
                    Assert.Throws<InvalidDataException>(() => WriteTwoFragments(picture, capacity));
                    picture[scan + i] = 0;
                    picture[scan + i + 1] = 0;
                }
            }
        }

        private static void WriteTwoFragments(byte[] picture, int capacity)
        {
            RtpJpegPacketizer sender = new(picture);
            Span<byte> payload = stackalloc byte[140 + capacity];
            sender.TryWritePayload(payload, out _, out _);
            sender.TryWritePayload(payload, out _, out _);
        }

        private static RtpTrackReceiver CreateReceiver(MediaBufferAllocator allocator, int width, int height)
        {
            RtpPayloadDescription format = new(26, MediaKind.Video, "JPEG", 90000, 1) { Width = width, Height = height };
            return new(26, new RtpJpegDepacketizerFactory().Create(format, 0, allocator)!);
        }

        private static byte[] Payload(byte[] input)
        {
            RtpJpegPacketizer sender = new(input);
            byte[] output = new byte[2048];
            Assert.True(sender.TryWritePayload(output, out int size, out bool marker));
            Assert.True(marker);
            return output[..size];
        }

        private static byte[] Pixels(JpegImage image)
        {
            byte[] result = new byte[image.Width * image.Height * 4];
            image.WriteRgbaTo(result, JpegColorSpace.YCbCr);
            return result;
        }

        private static int Find(byte[] bytes, byte code) => bytes.AsSpan().IndexOf((ReadOnlySpan<byte>)[255, code]);

        private static Task<byte[]> Load(string name) =>
            File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Jpeg", name + ".jpg"));
    }
}
