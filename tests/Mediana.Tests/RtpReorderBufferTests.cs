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
        public void UnrelatedSourcesCannotConfirmARestartBeforeTheAnnouncedSequenceArrives()
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Receiver(allocator);
            receiver.SetInitialSequence(42);
            Assert.False(receiver.Push(Packet(12000)));
            Assert.False(receiver.Push(Packet(12001) with { SynchronizationSource = 99 }));
            Assert.Null(receiver.SynchronizationSource);
            Assert.True(receiver.Push(Packet(42)));
            receiver.Read()!.Dispose();
            Assert.Equal(42u, receiver.SynchronizationSource);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(40)]
        public void OutlierDoesNotCreateAGapOrSuppressTheOriginalSequence(int delay)
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Receiver(allocator);
            using RtpReorderBuffer reorder = new(receiver, TimeSpan.FromMilliseconds(delay), allocator);
            Assert.True(reorder.Push(Packet(42)));
            receiver.Read()!.Dispose();
            Assert.False(reorder.Push(Packet(12000)));
            Assert.Equal((ushort)43, receiver.ExpectedSequence);
            Assert.Null(reorder.TimeUntilReady());
            Assert.Equal(0, allocator.AllocatedBytes);
            foreach (ushort sequence in new ushort[] { 43, 44 })
            {
                Assert.True(reorder.Push(Packet(sequence)));
                using MediaPacket packet = Assert.IsType<MediaPacket>(receiver.Read());
                Assert.Equal(sequence - 42, packet.PresentationTime?.Value);
            }
            Assert.False(reorder.Push(Packet(12001)));
            Assert.Equal((ushort)45, receiver.ExpectedSequence);
        }

        [Theory]
        [InlineData(42, 12000)]
        [InlineData(12000, 42)]
        [InlineData(12000, 65535)]
        public void ConfirmedRestartDropsBufferedPacketsFromTheOldSequence(ushort first, ushort restart)
        {
            MediaBufferAllocator allocator = new(4096);
            using RtpTrackReceiver receiver = Receiver(allocator);
            using RtpReorderBuffer reorder = new(receiver, TimeSpan.FromSeconds(1), allocator);
            Assert.True(reorder.Push(Packet(first)));
            receiver.Read()!.Dispose();
            Assert.False(reorder.Push(Packet((ushort)(first + 2))));
            Assert.True(allocator.AllocatedBytes > 0);
            Assert.False(reorder.Push(Packet(restart)));
            Assert.True(reorder.Push(Packet(unchecked((ushort)(restart + 1)))));
            receiver.Read()!.Dispose();
            Assert.Equal(unchecked((ushort)(restart + 2)), receiver.ExpectedSequence);
            Assert.Null(reorder.TimeUntilReady());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void LossAndRestartHaveDistinctSequenceAccounting()
        {
            MediaBufferAllocator allocator = new(4096);
            ObservedRtpDepacketizer audio = new(new RtpAudioDepacketizerFactory().Create(
                new(96, MediaKind.Audio, "PCMU", 8000, 1), 0, allocator)!);
            using RtpTrackReceiver receiver = new(96, audio);
            RtcpReceptionStatistics stats = new(42);
            Push(65535, true);
            Push(0, true);
            Assert.Equal(0, audio.MissingPackets);
            Push(2999, true);
            Assert.Equal(2998, audio.MissingPackets);
            Assert.Equal(2998, stats.CurrentReport?.CumulativeLost);
            Assert.Equal(65536u + 2999, stats.CurrentReport?.ExtendedHighestSequence);
            Push(5999, false);
            Assert.Equal((ushort)3000, receiver.ExpectedSequence);
            Push(6000, true);
            Assert.Equal(1, audio.MissingPackets);
            Assert.Equal(0, stats.CurrentReport?.CumulativeLost);
            Assert.Equal(6000u, stats.CurrentReport?.ExtendedHighestSequence);
            Push(6001, true);
            Assert.Equal(0, audio.MissingPackets);
            Assert.Equal(0, allocator.AllocatedBytes);

            void Push(ushort sequence, bool accepted)
            {
                stats.RecordPacket(sequence, sequence, sequence);
                Assert.Equal(accepted, receiver.Push(Packet(sequence)));
                using MediaPacket? packet = receiver.Read();
                Assert.Equal(accepted, packet is not null);
            }
        }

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
