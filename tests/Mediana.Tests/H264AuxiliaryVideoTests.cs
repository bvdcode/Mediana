// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Text;
using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Tests
{
    public class H264AuxiliaryVideoTests
    {
        [Fact]
        public async Task AvccIdentifiesTheAlphaPlaneAndInspectsPairedRestartHeaders()
        {
            byte[] sequence = H264MetadataTestInput.Sequence(widthMbs: 1, heightMapUnits: 1, profile: 100);
            byte[] extension = Extension(8, 255, 0, false);
            byte[] configuration = [.. H264MetadataTestInput.Configuration([sequence], [H264MetadataTestInput.Picture()]),
                0xfd, 0xf8, 0xf8, 1, 0, (byte)extension.Length, .. extension];
            EncodedStreamInfo stream = new(0, MediaKind.Video, "h264", StreamFormats.Avc, new(1, 25), configuration);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(new H264StreamMetadataReader().Read(stream));
            Assert.Equal(VideoPixelFormat.Yuva420P8, Assert.Single(metadata.Configurations).PixelFormat);
            MediaBufferAllocator allocator = new(1_048_576);
            H264RandomAccessInspector inspector = new(stream);
            byte[] color = LengthPrefixed(Pcm(0x65, 8, false));
            byte[] alpha = LengthPrefixed(Pcm(0x73, 8, true));
            byte[] samples = [.. color, .. alpha];
            using (MediaPacket paired = H264DecoderTests.Packet(allocator, samples))
            using (MediaPacket missing = H264DecoderTests.Packet(allocator, color))
            {
                Assert.True(inspector.IsIdr(paired));
                Assert.Throws<InvalidDataException>(() => inspector.IsIdr(missing));
                Assert.Equal(RandomAccessInspection.Independent,
                    await inspector.InspectAsync(samples.Length, (offset, target, _) =>
                    {
                        samples.AsMemory(offset, target.Length).CopyTo(target);
                        return ValueTask.CompletedTask;
                    }, allocator));
                using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory().Create(stream, allocator);
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(paired));
                decoder.CompleteInput();
                using VideoFrame frame = decoder.Receive().Value;
                Verify(frame, 8, 0, 17, 255);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(8, 255, 0, false, 0, 17, 255)]
        [InlineData(8, 10, 266, true, 255, 247, 10)]
        [InlineData(10, 1023, 0, false, 0, 17, 1023)]
        public async Task PublishesAlphaAndRetainsItsOwnReferencePictures(int depth, int opaque, int transparent,
            bool increment, int first, int second, int third)
        {
            byte[] input =
            [
                .. AnnexB(H264MetadataTestInput.Sequence(widthMbs: 1, heightMapUnits: 1, profile: 77)),
                .. AnnexB(Extension(depth, opaque, transparent, increment)),
                .. AnnexB(H264MetadataTestInput.Picture()),
                .. AnnexB(Pcm(0x65, 8, false)),
                .. AnnexB(Pcm(0x73, depth, true)),
                .. AnnexB(Skip(0x41)),
                .. AnnexB(Skip(0x53))
            ];
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new H264ElementaryReaderFactory())
                .AddVideoDecoder(new H264AnnexBDecoderFactory())
                .Build();
            MediaBufferAllocator allocator = new(1_048_576);
            await using ShortReadSource source = new(input);
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                using VideoFrame a = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                using VideoFrame b = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Null(await session.ReadFrameAsync());
                Verify(a, depth, first, second, third);
                Verify(b, depth, first, second, third);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void Verify(VideoFrame frame, int depth, int first, int second, int third)
        {
            PlanarVideoPixelFormat pixelFormat = Assert.IsType<PlanarVideoPixelFormat>(frame.Format.PixelFormat);
            Assert.Equal(depth, pixelFormat.AlphaBitDepth);
            Assert.Equal(4, frame.Planes.Count);
            Assert.Equal(16, frame.Planes[3].Height);
            Assert.False(frame.GetRow(0, 0).ContainsAnyExcept((byte)64));
            Assert.False(frame.GetRow(1, 0).ContainsAnyExcept((byte)128));
            Assert.False(frame.GetRow(2, 0).ContainsAnyExcept((byte)128));
            for (int row = 0; row < frame.Planes[3].Height; row++)
            {
                ReadOnlySpan<byte> bytes = frame.GetRow(3, row);
                for (int col = 0; col < 16; col++)
                {
                    int position = (row * 16 + col) % 3;
                    int expected = position switch
                    {
                        0 => first,
                        1 => second,
                        2 => third,
                        _ => throw new InvalidOperationException()
                    };
                    int actual = depth == 8 ? bytes[col] : MemoryMarshal.Cast<byte, ushort>(bytes)[col];
                    Assert.Equal(expected, actual);
                }
            }
        }

        private static byte[] AnnexB(byte[] nal) => [0, 0, 1, .. nal];

        private static byte[] LengthPrefixed(byte[] nal) => [0, 0, (byte)(nal.Length >> 8), (byte)(nal.Length & 255), .. nal];

        private static byte[] Extension(int depth, int opaque, int transparent, bool increment)
        {
            string bits = "1" + H264TestBits.Ue(1) + H264TestBits.Ue(depth - 8) + (increment ? "1" : "0")
                + Binary(opaque, depth + 1) + Binary(transparent, depth + 1) + "0";
            return [0x6d, .. H264TestBits.Rbsp(bits)];
        }

        private static byte[] Pcm(byte header, int bitDepth, bool auxiliary)
        {
            StringBuilder bits = new("10111000010000001010");
            bits.Append(H264TestBits.Ue(25));
            bits.Append('0', (8 - bits.Length % 8) % 8);
            int maximum = (1 << bitDepth) - 1;
            int[] samples = auxiliary ? [0, 17, maximum] : [64];
            for (int index = 0; index < 256; index++)
            {
                bits.Append(Binary(samples[index % samples.Length], bitDepth));
            }
            if (!auxiliary)
            {
                for (int index = 0; index < 128; index++)
                {
                    bits.Append("10000000");
                }
            }
            return [header, .. H264TestBits.Rbsp(bits.ToString())];
        }

        private static byte[] Skip(byte header) => [header, .. H264TestBits.Rbsp("111000100100001010010")];

        private static string Binary(int value, int width) => Convert.ToString(value, 2).PadLeft(width, '0');
    }
}
