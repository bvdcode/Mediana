// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class H264PublicCabacTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(0xe0)]
        public async Task CompatibleDecoderReportsExtraCabacTailAndKeepsTheFrame(byte extra)
        {
            (EncodedStreamInfo stream, byte[][] packets) = await H264DecoderTests.InputAsync("avc-aac.mp4");
            byte[] packetBytes = [.. packets[0], extra];
            int lastNal = 0;
            for (int offset = 0; offset < packets[0].Length;)
            {
                lastNal = offset;
                offset += sizeof(int) + BinaryPrimitives.ReadInt32BigEndian(packetBytes.AsSpan(offset));
            }
            Assert.Equal(5, packetBytes[lastNal + sizeof(int)] & 31);
            BinaryPrimitives.WriteInt32BigEndian(packetBytes.AsSpan(lastNal), packetBytes.Length - lastNal - sizeof(int));
            MediaBufferAllocator allocator = new(1024 * 1024);
            using MediaPacket packet = H264DecoderTests.Packet(allocator, packetBytes);
            List<string> warnings = [];
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory(null, warnings.Add).Create(stream, allocator);
            byte[] expected = await Mp4TestData.ReadAsync("avc-aac.frame0.yuv");
            for (int attempt = 0; attempt < 2; attempt++)
            {
                decoder.TrySend(packet);
                decoder.CompleteInput();
                using VideoFrame frame = decoder.Receive().Value;
                H264TestInput.VerifyFrame(frame, expected);
                decoder.Reset();
            }
            Assert.Contains("CABAC slice terminator", Assert.Single(warnings), StringComparison.Ordinal);
            using IMediaCodec<MediaPacket, VideoFrame> strict = new H264DecoderFactory(new() { ValidationMode = MediaValidationMode.Strict })
                .Create(stream, allocator);
            Assert.Throws<InvalidDataException>(() => strict.TrySend(packet));
            byte[] truncated = packets[0][..(lastNal + sizeof(int) + 16)];
            BinaryPrimitives.WriteInt32BigEndian(truncated.AsSpan(lastNal), 16);
            using MediaPacket incomplete = H264DecoderTests.Packet(allocator, truncated);
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(incomplete));
            Assert.Single(warnings);
        }

        [Fact]
        public async Task HighProfileIntraDrainsAndTheReturnedFrameSurvivesResetAndDisposal()
        {
            (EncodedStreamInfo stream, byte[][] packets) = await H264DecoderTests.InputAsync("avc-aac.mp4");
            H264DecoderFactory factory = new();
            Assert.Null(factory.GetUnsupportedReason(stream));
            MediaBufferAllocator allocator = new(1024 * 1024);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(stream, allocator);
            using MediaPacket packet = H264DecoderTests.Packet(allocator, packets[0]);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            decoder.CompleteInput();
            using VideoFrame frame = decoder.Receive().Value;
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
            decoder.Reset();
            decoder.Dispose();
            packet.Dispose();
            H264TestInput.VerifyFrame(frame, await Mp4TestData.ReadAsync("avc-aac.frame0.yuv"));
            Assert.Equal(frame.Data.Length, allocator.AllocatedBytes);
            frame.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task MissingReferenceOrCancellationReleasesDelayedStorageAndResetRecovers(bool cancel)
        {
            (EncodedStreamInfo stream, byte[][] packets) = await H264DecoderTests.InputAsync("avc-aac.mp4");
            MediaBufferAllocator allocator = new(1024 * 1024);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory().Create(stream, allocator);
            using MediaPacket first = H264DecoderTests.Packet(allocator, packets[0]);
            using MediaPacket second = H264DecoderTests.Packet(allocator, packets[2]);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(first));
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            if (cancel)
            {
                Assert.Throws<OperationCanceledException>(() => decoder.TrySend(second, new CancellationToken(true)));
            }
            else
            {
                Assert.Throws<InvalidDataException>(() => decoder.TrySend(second));
            }
            Assert.Equal(first.Data.Length + second.Data.Length, allocator.AllocatedBytes);
            Assert.Throws<InvalidOperationException>(() => decoder.Receive());
            decoder.Reset();
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(first));
            decoder.CompleteInput();
            using VideoFrame frame = decoder.Receive().Value;
            H264TestInput.VerifyFrame(frame, await Mp4TestData.ReadAsync("avc-aac.frame0.yuv"));
            decoder.Dispose();
            frame.Dispose();
            first.Dispose();
            second.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
