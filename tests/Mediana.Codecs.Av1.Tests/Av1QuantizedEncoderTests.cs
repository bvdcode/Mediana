// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Codecs.Av1.Tests
{
    public class Av1QuantizedEncoderTests
    {
        [Theory]
        [InlineData(1, 1, true)]
        [InlineData(7, 3, false)]
        [InlineData(13, 19, false)]
        [InlineData(65, 67, false)]
        [InlineData(113, 93, true)]
        public void QuantizationDrainsFramesAtOddEdges(int width, int height, bool monochrome)
        {
            VideoFormat format = new(width, height, monochrome ? VideoPixelFormat.Gray8 : VideoPixelFormat.Yuv420P8);
            TimeBase clock = new(1, 25000);
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            int fine = EncodeAndDecode(format, clock, allocator, 32);
            int coarse = EncodeAndDecode(format, clock, allocator, 192);
            Assert.True(coarse <= fine);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task WritesAv1Mp4WithExactPacketTimingAndPayload(bool fragmented)
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            TimeBase clock = new(1001, 30000);
            VideoFormat format = new(75, 63, VideoPixelFormat.Yuv420P8, sampleAspectRatio: new(4, 3));
            await using MemoryStream movie = new();
            using (IMediaEncoder<VideoFrame> encoder = new Av1EncoderFactory(128).Create(format, clock, allocator))
            using (VideoFrame source = Av1LosslessEncoderTests.CreateFrame(format, clock, allocator, 1))
            {
                using VideoFrame frame = source.WithTiming(new(0, clock), new(1, clock));
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                using MediaPacket encoded = encoder.Receive().Value;
                Assert.Equal(1, encoded.Data.Span[0] >> 3);
                using MediaPacket invalidSync = WithoutSequenceHeader(encoded);
                if (fragmented)
                {
                    Mp4VideoTrackDefinition track = new(encoder.Stream, format);
                    await Mp4EncodedFragmentWriter.WriteInitializationAsync([track], movie, allocator);
                    long before = movie.Length;
                    await Assert.ThrowsAsync<InvalidDataException>(async () =>
                        await Mp4EncodedFragmentWriter.WriteFragmentAsync([new(track, [invalidSync])], 1, movie, allocator));
                    Assert.Equal(before, movie.Length);
                    await Mp4EncodedFragmentWriter.WriteFragmentAsync([new(track, [encoded])], 1, movie, allocator);
                }
                else
                {
                    await using IContainerWriter writer = new Mp4WriterFactory().Create(movie, [encoder.Stream], allocator);
                    await Assert.ThrowsAsync<InvalidDataException>(async () => await writer.WritePacketAsync(invalidSync));
                    Assert.Equal(0, movie.Length);
                    await writer.WritePacketAsync(encoded);
                    await writer.CompleteAsync();
                }
                Assert.True(movie.ToArray().AsSpan(8, 32).IndexOf("av01"u8) >= 0);
                movie.Position = 0;
                await using RandomAccessStreamByteSource sourceBytes = new(movie, leaveOpen: true);
                await using Mp4Reader reader = await Mp4Reader.OpenAsync(sourceBytes, allocator);
                Assert.Equal("av1", reader.Streams[0].CodecId);
                using MediaPacket result = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(encoded.PresentationTime, result.PresentationTime);
                Assert.Equal(encoded.DecodeTime, result.DecodeTime);
                MediaDuration duration = Assert.IsType<MediaDuration>(result.Duration);
                Assert.Equal(new MediaTimestamp(1, clock), new MediaTimestamp(duration.Value, duration.TimeBase));
                Assert.True(result.Data.Span.SequenceEqual(encoded.Data.Span));
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static MediaPacket WithoutSequenceHeader(MediaPacket packet)
        {
            using MediaBuffer source = packet.RetainData();
            Av1ObuReader obus = new(source.Memory.Span);
            Assert.True(obus.TryRead(out int type, out _) && type == 1);
            using MediaBuffer frame = source.Slice(obus.ByteOffset, source.Memory.Length - obus.ByteOffset);
            return new(packet.StreamIndex, frame, packet.PresentationTime, packet.DecodeTime, packet.Duration, isKeyFrame: true);
        }

        private static int EncodeAndDecode(VideoFormat format, TimeBase clock, MediaBufferAllocator allocator, int quantizer)
        {
            int bytes = 0;
            using IMediaEncoder<VideoFrame> encoder = new Av1EncoderFactory(quantizer).Create(format, clock, allocator);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new Av1DecoderFactory().Create(encoder.Stream, allocator);
            for (int index = 0; index < 3; index++)
            {
                using VideoFrame input = Av1LosslessEncoderTests.CreateFrame(format, clock, allocator, index);
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                using MediaPacket packet = encoder.Receive().Value;
                Assert.True(packet.IsKeyFrame);
                bytes += packet.Data.Length;
                Av1ObuReader obus = new(packet.Data.Span);
                Assert.True(obus.TryRead(out int type, out _) && type == 1);
                Assert.True(obus.TryRead(out type, out _) && type == 6);
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                using VideoFrame decoded = decoder.Receive().Value;
                Assert.Equal(input.Timestamp, decoded.Timestamp);
                Assert.Equal(format.Width, decoded.Format.Width);
                Assert.Equal(format.Height, decoded.Format.Height);
                if (index == 0)
                {
                    for (int plane = 0; plane < decoded.Planes.Count; plane++)
                    {
                        for (int row = 0; row < decoded.Planes[plane].Height; row++)
                        {
                            Assert.Equal(-1, decoded.GetRow(plane, row).IndexOfAnyExcept((byte)128));
                        }
                    }
                }
            }
            return bytes;
        }
    }
}
