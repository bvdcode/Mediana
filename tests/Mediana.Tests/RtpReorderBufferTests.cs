// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpReorderBufferTests
    {
        [Fact]
        public void SeveralGapsShareTheOriginalDeadlineAcrossSequenceWrap()
        {
            MediaBufferAllocator allocator = new(4096);
            ProgressTestContext clock = new();
            using RtpTrackReceiver receiver = Receiver(allocator);
            using RtpReorderBuffer reorder = new(receiver, TimeSpan.FromMilliseconds(40), allocator, clock);
            receiver.SetOrigin(0, 65534);
            Assert.False(reorder.Push(Packet(1)));
            Assert.False(reorder.Push(Packet(3)));
            clock.Advance(TimeSpan.FromMilliseconds(30));
            Assert.False(reorder.Push(Packet(65535)));
            Assert.Equal(TimeSpan.FromMilliseconds(10), reorder.TimeUntilReady());
            clock.Advance(TimeSpan.FromMilliseconds(10));
            foreach (ushort expected in new ushort[] { 65535, 1, 3 })
            {
                Assert.Equal(TimeSpan.Zero, reorder.TimeUntilReady());
                Assert.True(reorder.TryRelease());
                using MediaPacket packet = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.Equal((byte)expected, packet.Data.Span[0]);
            }
            Assert.Null(reorder.TimeUntilReady());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void FillingOneGapPreservesTheRemainingWaitForLaterPackets()
        {
            MediaBufferAllocator allocator = new(4096);
            ProgressTestContext clock = new();
            using RtpTrackReceiver receiver = Receiver(allocator);
            using RtpReorderBuffer reorder = new(receiver, TimeSpan.FromMilliseconds(40), allocator, clock);
            receiver.SetOrigin(0, 2);
            Assert.False(reorder.Push(Packet(3)));
            clock.Advance(TimeSpan.FromMilliseconds(10));
            Assert.False(reorder.Push(Packet(5)));
            clock.Advance(TimeSpan.FromMilliseconds(20));
            Assert.True(reorder.Push(Packet(2)));
            receiver.Read()!.Dispose();
            Assert.False(reorder.Push(Packet(3)));
            Assert.True(reorder.TryRelease());
            receiver.Read()!.Dispose();
            Assert.Equal(TimeSpan.FromMilliseconds(20), reorder.TimeUntilReady());
            Assert.False(reorder.TryRelease());
            clock.Advance(TimeSpan.FromMilliseconds(20));
            Assert.True(reorder.TryRelease());
            receiver.Read()!.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static RtpTrackReceiver Receiver(MediaBufferAllocator allocator) => new(96,
            new RtpAudioDepacketizerFactory().Create(new(96, MediaKind.Audio, "PCMU", 8000, 1), 0, allocator)!);

        private static RtpPacket Packet(ushort sequence) => new(96, false, sequence, sequence, 42, new byte[] { (byte)sequence });
    }
}
