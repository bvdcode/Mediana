// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Codecs.Jpeg;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpJpegTests
    {
        private static readonly TimeBase rtpClock = new(1, 90000);

        [Fact]
        public void JpegUsesTheOnvifFrameSizeAndStopsAtEoi()
        {
            MediaBufferAllocator allocator = new(1 << 20);
            using IRtpDepacketizer depacketizer = Create(allocator);
            // Four zero Y blocks and one zero block per chroma component in a single 4:2:0 MCU.
            byte[] a = [0, 0, 0, 0, 1, 50, 0, 0, 0x28, 0xa2];
            byte[] b = [0, 0, 0, 2, 1, 50, 0, 0, 0x8a, 0x00, 255, 217, 4, 5];
            byte[] dimensions = [255, 192, 0, 8, 8, 0, 16, 0, 16, 0, 255, 255];
            depacketizer.Push(new RtpPacket(26, false, 1, 0, 11, a)
            {
                HeaderExtensionProfile = 0xffd8,
                HeaderExtension = dimensions
            }, new(0, rtpClock), 0);
            Assert.Null(depacketizer.Read());
            depacketizer.Push(new(26, true, 2, 0, 11, b), new(0, rtpClock), 0);
            VerifyGrayFrame(depacketizer, allocator, 16, new(0, rtpClock));
        }

        [Fact]
        public void JpegRetainsStandaloneExtensionAcrossReorderingAndDropsBrokenPictures()
        {
            MediaBufferAllocator allocator = new(1 << 20);
            IRtpDepacketizer depacketizer = Create(allocator);
            using RtpTrackReceiver receiver = new(26, depacketizer);
            using RtpReorderBuffer reorder = new(receiver, TimeSpan.FromMinutes(1), allocator);
            receiver.SetOrigin(0, 10);
            byte[] dimensions = [255, 192, 0, 8, 8, 0, 16, 0, 16, 0, 255, 255];
            Assert.False(reorder.Push(new RtpPacket(26, false, 11, 3600, 11, ReadOnlyMemory<byte>.Empty)
            {
                HeaderExtensionProfile = 0xffd8,
                HeaderExtension = dimensions
            }));
            Array.Clear(dimensions);
            Assert.True(reorder.Push(new(26, false, 10, 0, 11, new byte[] { 0, 0, 0, 0, 1, 50, 2, 2, 0x28 })));
            Assert.True(reorder.TryRelease());
            Assert.Null(receiver.Read());
            Assert.True(reorder.Push(new(26, true, 12, 3600, 11,
                new byte[] { 0, 0, 0, 0, 1, 50, 0, 0, 0x28, 0xa2, 0x8a, 0 })));
            VerifyGrayFrame(depacketizer, allocator, 16, new(3600, rtpClock));
        }

        [Fact]
        public void JpegSizeEstimateRespectsTheRemainingParentBudget()
        {
            MediaBufferAllocator parent = new(16384);
            MediaBufferAllocator allocator = parent.CreateScope(long.MaxValue);
            using IRtpDepacketizer depacketizer = Create(allocator);
            byte[] large = new byte[8 + 4096];
            new byte[] { 0, 0, 0, 0, 1, 50, 2, 2 }.CopyTo(large, 0);
            depacketizer.Push(new(26, true, 1, 0, 11, large), new(0, rtpClock), 0);
            Assert.IsType<MediaPacket>(depacketizer.Read()).Dispose();
            using WritableMediaBuffer otherTrack = parent.Allocate(15360);
            byte[] small = [0, 0, 0, 0, 1, 50, 2, 2, 0x28, 0xa2, 0x8a, 0];
            depacketizer.Push(new(26, true, 2, 3600, 11, small), new(3600, rtpClock), 0);
            using MediaPacket picture = Assert.IsType<MediaPacket>(depacketizer.Read());
            Assert.True(picture.Data.Length < 1024);
            Assert.InRange(allocator.AllocatedBytes, picture.Data.Length, 1024L);
        }

        [Fact]
        public void JpegReconstructsExtendedSequentialFrameWithSixteenBitTables()
        {
            MediaBufferAllocator allocator = new(1 << 20);
            using IRtpDepacketizer depacketizer = Create(allocator);
            byte[] payload = new byte[12 + 256 + 4];
            new byte[] { 0, 0, 0, 0, 1, 255, 2, 2, 0, 3, 1, 0 }.CopyTo(payload, 0);
            payload.AsSpan(12, 256).Fill(1);
            new byte[] { 0x28, 0xa2, 0x8a, 0 }.CopyTo(payload, 268);
            depacketizer.Push(new(26, true, 0, 0, 11, payload), new(0, rtpClock), 0);
            VerifyGrayFrame(depacketizer, allocator, 16, new(0, rtpClock));
        }

        [Fact]
        public void JpegRestartsAcrossMcusAndReusesItsSingleQuantizationTable()
        {
            MediaBufferAllocator allocator = new(1 << 20);
            using IRtpDepacketizer depacketizer = Create(allocator);
            byte[] tables = new byte[64];
            Array.Fill(tables, (byte)9);
            byte[] scan = [0x28, 0xa2, 0x8a, 0x00, 0xff, 0xd0, 0x28, 0xa2, 0x8a, 0x00];
            for (int frame = 0; frame < 2; frame++)
            {
                byte[] sentTables = frame == 0 ? tables : [];
                byte[] payload = new byte[16 + sentTables.Length + scan.Length];
                new byte[] { 0, 0, 0, 0, 65, 128, 2, 4, 0, 1, 255, 255 }.CopyTo(payload, 0);
                BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(14), (ushort)sentTables.Length);
                sentTables.CopyTo(payload.AsSpan(16));
                scan.CopyTo(payload.AsSpan(16 + sentTables.Length));
                uint timestamp = (uint)frame * 3600;
                depacketizer.Push(new(26, true, (ushort)frame, timestamp, 11, payload), new(timestamp, rtpClock), 0);
                VerifyGrayFrame(depacketizer, allocator, 32, new(timestamp, rtpClock));
            }
        }

        private static IRtpDepacketizer Create(MediaBufferAllocator allocator) =>
            Assert.IsAssignableFrom<IRtpDepacketizer>(new RtpJpegDepacketizerFactory()
                .Create(new(26, MediaKind.Video, "JPEG", 90000, 1), 0, allocator));

        private static void VerifyGrayFrame(IRtpDepacketizer depacketizer, MediaBufferAllocator allocator,
            int height, MediaTimestamp timestamp)
        {
            using MediaPacket jpeg = Assert.IsType<MediaPacket>(depacketizer.Read());
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new MjpegDecoderFactory().Create(depacketizer.Stream, allocator);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(jpeg));
            using VideoFrame image = decoder.Receive().Value;
            Assert.Equal(16, image.Format.Width);
            Assert.Equal(height, image.Format.Height);
            Assert.Equal(timestamp, image.Timestamp);
            ReadOnlySpan<byte> gray = [128, 128, 128, 255];
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<byte> pixels = image.GetRow(0, y);
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    Assert.True(pixels.Slice(i, 4).SequenceEqual(gray));
                }
            }
        }
    }
}
