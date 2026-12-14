// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpVp8Tests
    {
        private static ReadOnlySpan<byte> Key => [0x50, 0, 0, 0x9d, 1, 0x2a, 16, 0, 16, 0, 1, 2, 3, 4];
        private static ReadOnlySpan<byte> Delta => [0x51, 0, 0, 1, 2, 3];

        [Fact]
        public void DescriptorSeparatesOptionalFieldsAndIgnoresReservedBits()
        {
            ReadOnlySpan<byte> payload = [0xf8, 0xff, 0x92, 0x34, 0xa5, 0xb7, 0x50];
            for (int end = 0; end < payload.Length; end++)
            {
                Assert.False(RtpVp8PayloadDescriptor.TryParse(payload[..end], out _));
            }
            Assert.True(RtpVp8PayloadDescriptor.TryParse(payload, out RtpVp8PayloadDescriptor full));
            Assert.Equal(new RtpVp8PayloadDescriptor(6, true, true, 0, 0x1234, 0xa5, 2, true, 23), full);
            Assert.True(full.StartsFrame);
            Assert.True(RtpVp8PayloadDescriptor.TryParse([0x92, 0x10, 0xff, 1], out RtpVp8PayloadDescriptor key));
            Assert.Equal(new RtpVp8PayloadDescriptor(3, false, true, 2, null, null, null, false, 31), key);
            Assert.False(key.StartsFrame);
            Assert.True(RtpVp8PayloadDescriptor.TryParse([0x80, 0xa0, 7, 0x5f, 1], out RtpVp8PayloadDescriptor layer));
            Assert.Equal(new RtpVp8PayloadDescriptor(4, false, false, 0, 7, null, 1, false, null), layer);
            Assert.False(RtpVp8PayloadDescriptor.TryParse([0x80, 0x40, 1, 2], out _));
        }

        [Theory]
        [InlineData(null, "30")]
        [InlineData(0, "B08000")]
        [InlineData(127, "B0807F")]
        [InlineData(128, "B0808080")]
        [InlineData(32767, "B080FFFF")]
        public void FragmenterWritesExactPictureIdsAndMarkerOnlyOnLastPacket(int? id, string hex)
        {
            byte[] expected = Convert.FromHexString(hex);
            RtpVp8Packetizer sender = new(Delta, (ushort?)id, nonReference: true);
            Span<byte> buffer = stackalloc byte[expected.Length + 3];
            Assert.True(sender.TryWritePayload(buffer, out int written, out bool marker));
            Assert.Equal(buffer.Length, written);
            Assert.False(marker);
            Assert.True(buffer[..expected.Length].SequenceEqual(expected));
            Assert.True(buffer[expected.Length..].SequenceEqual(Delta[..3]));
            expected[0] &= 0xef;
            Assert.True(sender.TryWritePayload(buffer, out written, out marker));
            Assert.Equal(buffer.Length, written);
            Assert.True(marker);
            Assert.True(buffer[..expected.Length].SequenceEqual(expected));
            Assert.True(buffer[expected.Length..].SequenceEqual(Delta[3..]));
            Assert.False(sender.TryWritePayload(buffer, out written, out marker));
            Assert.Equal(0, written);
            Assert.False(marker);
        }

        [Fact]
        public void RejectsInvalidDescriptorSizesAndPayloadMappings()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new RtpVp8Packetizer(Key, 0x8000));
            Assert.Throws<ArgumentException>(() => new RtpVp8Packetizer(Key).TryWritePayload(new byte[3], out _, out _));
            RtpVp8DepacketizerFactory factory = new();
            MediaBufferAllocator allocator = new(4096);
            RtpPayloadDescription payload = new(96, MediaKind.Video, "VP8", 90000, 1);
            Assert.Null(factory.Create(payload with { Kind = MediaKind.Audio }, 0, allocator));
            Assert.Null(factory.Create(payload with { Encoding = "VP9" }, 0, allocator));
            Assert.Null(factory.Create(payload with { ClockRate = 8000 }, 0, allocator));
        }

        [Fact]
        public void CollectsPartitionsFromBorrowedPacketsAcrossWrap()
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Create(allocator);
            Assert.Equal(StreamFormats.Vp8, receiver.Stream.Format);
            byte[] first = [0x90, 0x80, 1, .. Key[..12]];
            Push(receiver, 65534, 0xfffffff0, false, first);
            first.AsSpan().Clear();
            Push(receiver, 65535, 0xfffffff0, false, [0x11, 3]);
            Assert.Null(receiver.Read());
            Push(receiver, 0, 0xfffffff0, true, [1, 4]);
            CheckFrame(receiver, true, 0);
            byte[] next = [0x10, .. Delta];
            Push(receiver, 1, 0x10, true, next);
            next.AsSpan().Clear();
            CheckFrame(receiver, false, 32);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OnlyLosingANonReferenceFramePreservesTheReferenceChain(bool disposable)
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Create(allocator);
            Push(receiver, 1, 0, true, [0x10, .. Key]);
            CheckFrame(receiver, true, 0);
            byte flag = disposable ? (byte)0x20 : (byte)0;
            Push(receiver, 2, 3000, false, [(byte)(flag | 0x10), .. Delta[..3]]);
            Push(receiver, 4, 3000, false, [flag, 2]);
            Push(receiver, 5, 3000, true, [flag, 3]);
            Assert.Null(receiver.Read());
            Push(receiver, 6, 6000, true, [0x10, .. Delta]);
            if (disposable)
            {
                CheckFrame(receiver, false, 6000);
            }
            else
            {
                Assert.Null(receiver.Read());
            }
            Push(receiver, 7, 9000, true, [0x10, .. Key]);
            CheckFrame(receiver, true, 9000);
            receiver.CompleteInput();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void MissingStartMissingMarkerAndPictureMismatchNeverPublishPartialFrames()
        {
            MediaBufferAllocator allocator = new(4096);
            using (RtpTrackReceiver receiver = Create(allocator))
            {
                Push(receiver, 0, 0, true, [0x10, .. Delta]);
                Assert.Null(receiver.Read());
                Push(receiver, 1, 100, false, [0x90, 0x80, 1, .. Key[..10]]);
                Push(receiver, 2, 100, true, [0x80, 0x80, 2, .. Key[10..]]);
                Assert.Null(receiver.Read());
                Push(receiver, 3, 200, false, [0x10, .. Key]);
                Push(receiver, 4, 300, true, [0, .. Key]);
                Assert.Null(receiver.Read());
                Push(receiver, 5, 400, false, [0x10, .. Key]);
                Push(receiver, 6, 500, true, [0x10, .. Delta]);
                Assert.Null(receiver.Read());
                Push(receiver, 7, 600, true, [0x10, .. Key]);
                Assert.Throws<InvalidOperationException>(() => Push(receiver, 8, 700, true, [0x10, .. Delta]));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void RejectsInvalidFragmentsAndReleasesUnfinishedFramesAtEndOfInput()
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Create(allocator);
            Assert.Throws<InvalidDataException>(() => Push(receiver, 1, 0, false, [0x80, 0x80]));
            Assert.Throws<InvalidDataException>(() => Push(receiver, 2, 1, false, [0x10, 0x50]));
            Assert.Throws<InvalidDataException>(() => Push(receiver, 3, 2, true, [0x10, 0x50, 0, 0]));
            Push(receiver, 4, 3, false, [0x10, .. Key[..10]]);
            Assert.True(allocator.AllocatedBytes > 0);
            receiver.CompleteInput();
            Assert.Null(receiver.Read());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void BorrowedFramesReuseFragmentStorageAndSinglePacketsUseTheirOwnPayload()
        {
            MediaBufferAllocator allocator = new(1024);
            using RtpVp8FrameAssembler assembler = new(allocator);
            byte[] first = [0x10, .. Key[..10]];
            byte[] last = [0, .. Key[10..]];
            byte[] single = [0x10, .. Delta];
            for (ushort i = 0; i < 9; i += 3)
            {
                Assert.False(assembler.TryAssemble(new(96, false, i, i, 42, first), 0, out ReadOnlySpan<byte> start, out _));
                Assert.True(start.IsEmpty);
                Assert.True(assembler.TryAssemble(new(96, true, (ushort)(i + 1), i, 42, last), 0,
                    out ReadOnlySpan<byte> frame, out Vp8FrameTag tag));
                Assert.True(frame.SequenceEqual(Key));
                Assert.True(tag.KeyFrame);
                Assert.True(assembler.TryAssemble(new(96, true, (ushort)(i + 2), i + 1u, 42, single), 0,
                    out frame, out tag));
                Assert.True(frame.SequenceEqual(Delta));
                Assert.True(frame.Overlaps(single));
                Assert.False(tag.KeyFrame);
            }
            Assert.Equal(1024, allocator.AllocatedBytes);
            Assert.Throws<ArgumentOutOfRangeException>(() => assembler.TryAssemble(default, -1, out _, out _));
            assembler.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Throws<ObjectDisposedException>(() => assembler.TryAssemble(default, 0, out _, out _));
        }

        [Fact]
        public void RetainedReceiverPacketsDoNotBorrowTheNextFramesWorkspace()
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Create(allocator);
            Push(receiver, 1, 0, false, [0x10, .. Key[..10]]);
            Push(receiver, 2, 0, true, [0, .. Key[10..]]);
            using MediaPacket first = Assert.IsType<MediaPacket>(receiver.Read());
            Push(receiver, 3, 3000, false, [0x10, .. Delta[..3]]);
            Push(receiver, 4, 3000, true, [0, .. Delta[3..]]);
            CheckFrame(receiver, false, 3000);
            receiver.CompleteInput();
            Assert.True(first.Data.Span.SequenceEqual(Key));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RetainedPayloadExposesOnlyCodedBytesAndKeepsTheWholeRentalCharged(bool fragmented)
        {
            using TestMemoryPool pool = new(2048);
            MediaBufferAllocator allocator = new(2048, pool);
            using RtpTrackReceiver receiver = Create(allocator);
            if (fragmented)
            {
                Push(receiver, 1, 0, false, [0x10, .. Key[..10]]);
                Push(receiver, 2, 0, true, [0, .. Key[10..]]);
            }
            else
            {
                Push(receiver, 1, 0, true, [0x10, .. Key]);
            }
            using MediaPacket packet = Assert.IsType<MediaPacket>(receiver.Read());
            using MediaBuffer retained = packet.RetainData();
            packet.Dispose();
            receiver.Dispose();
            Assert.Equal(2048, allocator.AllocatedBytes);
            Assert.Equal(0, pool.Returns);
            Assert.True(retained.Memory.Span.SequenceEqual(Key));
            retained.Dispose();
            Assert.Equal(1, pool.Returns);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static RtpTrackReceiver Create(MediaBufferAllocator allocator) =>
            new(96, new RtpVp8DepacketizerFactory().Create(new(96, MediaKind.Video, "vP8", 90000, 1), 4, allocator)!);

        private static void Push(RtpTrackReceiver receiver, ushort sequence, uint time, bool marker, byte[] payload) =>
            Assert.True(receiver.Push(new(96, marker, sequence, time, 42, payload)));

        private static void CheckFrame(RtpTrackReceiver receiver, bool key, long timestamp)
        {
            using MediaPacket packet = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.Equal(4, packet.StreamIndex);
            Assert.Equal(key, packet.IsKeyFrame);
            Assert.Equal(new MediaTimestamp(timestamp, new TimeBase(1, 90000)), packet.PresentationTime);
            Assert.True(packet.Data.Span.SequenceEqual(key ? Key : Delta));
        }
    }
}
