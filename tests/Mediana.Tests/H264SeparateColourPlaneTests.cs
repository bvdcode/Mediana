// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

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
    public class H264SeparateColourPlaneTests
    {
        [Fact]
        public void InterleavedSlicesRetainOneColourPictureAfterDecoderDisposal()
        {
            EncodedStreamInfo stream = Stream(width: 2);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(new H264StreamMetadataReader().Read(stream));
            H264SequenceMetadata sequence = Assert.IsType<H264SequenceMetadata>(Assert.Single(metadata.Configurations));
            Assert.True(sequence.SeparateColourPlane);
            Assert.Equal(VideoPixelFormat.Yuv444P8, sequence.PixelFormat);
            MediaBufferAllocator allocator = new(1_048_576);
            byte[] slices = Packet(Pcm(1), Pcm(0), Pcm(1, 1), Pcm(2), Pcm(2, 1), Pcm(0, 1));
            VideoFrame frame;
            using (MediaPacket packet = H264DecoderTests.Packet(allocator, slices))
            using (IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory().Create(stream, allocator))
            {
                Assert.True(new H264RandomAccessInspector(stream).IsIdr(packet));
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                decoder.CompleteInput();
                frame = decoder.Receive().Value;
            }
            using (frame)
            {
                Verify(frame, 2);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task AnnexBResolvesThePreviousPictureIndependentlyForEachPlane()
        {
            byte[] bytes =
            [
                .. AnnexB(Sequence(1)), .. AnnexB(H264MetadataTestInput.Picture()),
                .. AnnexB(Pcm(2)), .. AnnexB(Pcm(1)), .. AnnexB(Pcm(0)),
                .. AnnexB(Skip(0)), .. AnnexB(Skip(2)), .. AnnexB(Skip(1))
            ];
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new H264ElementaryReaderFactory())
                .AddVideoDecoder(new H264AnnexBDecoderFactory())
                .Build();
            MediaBufferAllocator allocator = new(1_048_576);
            await using ShortReadSource source = new(bytes);
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                using VideoFrame first = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                using VideoFrame second = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Null(await session.ReadFrameAsync());
                Verify(first, 1);
                Verify(second, 1);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(1, 2)]
        [InlineData(0, 1, 3)]
        [InlineData(0, 1, 0, 2)]
        [InlineData(0, 1, 2, 2)]
        public void InspectionAndDecodeRejectInvalidPlaneSets(params int[] planes)
        {
            EncodedStreamInfo stream = Stream(1);
            MediaBufferAllocator allocator = new(1_048_576);
            byte[] bytes = Packet(planes.Select(plane => Pcm(plane)).ToArray());
            using MediaPacket packet = H264DecoderTests.Packet(allocator, bytes);
            Assert.Throws<InvalidDataException>(() => new H264RandomAccessInspector(stream).IsIdr(packet));
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory().Create(stream, allocator);
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(packet));
        }

        [Fact]
        public void DamagedLastPlaneReleasesAllPendingStorageAndAllowsReset()
        {
            MediaBufferAllocator allocator = new(1_048_576);
            using (IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory().Create(Stream(1), allocator))
            {
                using (MediaPacket truncated = H264DecoderTests.Packet(allocator, Packet(Pcm(0), Pcm(1), Pcm(2)[..24])))
                {
                    Assert.Throws<InvalidDataException>(() => decoder.TrySend(truncated));
                }
                Assert.Equal(0, allocator.AllocatedBytes);
                decoder.Reset();
                using MediaPacket valid = H264DecoderTests.Packet(allocator, Packet(Pcm(0), Pcm(1), Pcm(2)));
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(valid));
                decoder.CompleteInput();
                using VideoFrame frame = decoder.Receive().Value;
                Verify(frame, 1);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void Verify(VideoFrame frame, int width)
        {
            Assert.Equal(VideoPixelFormat.Yuv444P8, frame.Format.PixelFormat);
            Assert.Equal(3, frame.Planes.Count);
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int row = 0; row < 16; row++)
                {
                    for (int block = 0; block < width; block++)
                    {
                        Assert.False(frame.GetRow(plane, row).Slice(16 * block, 16).ContainsAnyExcept(Sample(plane, block)));
                    }
                }
            }
        }

        private static EncodedStreamInfo Stream(int width) =>
            new(0, MediaKind.Video, "h264", StreamFormats.Avc, new(1, 25),
                H264MetadataTestInput.Configuration([Sequence(width)], [H264MetadataTestInput.Picture()]));

        private static byte[] Sequence(int width) => H264MetadataTestInput.Sequence(
            widthMbs: width, heightMapUnits: 1, profile: 244, chroma: 3, separateColourPlane: true);

        private static byte[] AnnexB(byte[] nal) => [0, 0, 1, .. nal];

        private static byte[] Packet(params byte[][] nals) => nals
            .SelectMany(nal => new byte[] { 0, 0, (byte)(nal.Length >> 8), (byte)(nal.Length & 255) }.Concat(nal)).ToArray();

        private static string Id(int plane) => Convert.ToString(plane, 2).PadLeft(2, '0');
        private static byte Sample(int plane, int block) => (byte)(32 + plane * 64 + block * 16);

        private static byte[] Pcm(int plane, int block = 0)
        {
            StringBuilder bits = new(H264TestBits.Ue(block) + "0111" + Id(plane) + "000010000001010");
            bits.Append(H264TestBits.Ue(25));
            bits.Append('0', (8 - bits.Length % 8) % 8);
            string sample = Convert.ToString(Sample(plane, block), 2).PadLeft(8, '0');
            for (int index = 0; index < 256; index++)
            {
                bits.Append(sample);
            }
            return [0x65, .. H264TestBits.Rbsp(bits.ToString())];
        }

        private static byte[] Skip(int plane) =>
            [0x41, .. H264TestBits.Rbsp("111" + Id(plane) + "000100100001010010")];
    }
}
