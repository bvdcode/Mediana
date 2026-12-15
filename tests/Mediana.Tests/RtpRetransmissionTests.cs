// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpRetransmissionTests
    {
        [Fact]
        public void WrapsInPlaceWithCsrcAndExtensionButWithoutOriginalPadding()
        {
            byte[] wire = Convert.FromHexString("B1E0FFFFFF1122330000002A01020304BEDE0001040302016162636400000004");
            RtpPacketWriter writer = new(97, 67, 65535);
            int size = writer.WriteRetransmission(wire, wire);
            Assert.Equal("91E1FFFFFF1122330000004301020304BEDE000104030201FFFF61626364", Convert.ToHexString(wire, 0, size));
            Assert.Equal(0, writer.NextSequence);
            Assert.Equal(new RtcpSenderReport(67, 1, 2, 1, 6), writer.CreateSenderReport(1, 2));
            Assert.True(RtpPacket.TryParse(wire.AsMemory(0, size), out RtpPacket packet));
            RtpRetransmissionFormat format = new(97, 96);
            Assert.True(format.TryRestore(packet, 42, out RtpPacket original));
            Assert.Equal(42u, original.SynchronizationSource);
            Assert.Equal(96, original.PayloadType);
            Assert.Equal(ushort.MaxValue, original.Sequence);
            Assert.Equal(0xff112233u, original.Timestamp);
            Assert.True(original.Marker);
            Assert.Equal((ushort)0xbede, original.HeaderExtensionProfile);
            Assert.Equal("04030201", Convert.ToHexString(original.HeaderExtension.Span));
            Assert.True(original.Payload.Span.SequenceEqual("abcd"u8));
            Assert.False(format.TryRestore(original, 42, out _));
            Assert.False(format.TryRestore(packet with { Payload = new byte[1] }, 42, out _));
        }

        [Fact]
        public void MatchesOnlyAnExplicitAssociationAndCompatibleClock()
        {
            RtpPayloadDescription media = new(96, MediaKind.Video, "H264", 90000, 1);
            RtpPayloadDescription rtx = new(97, MediaKind.Video, "RTX", 90000, 1, "rtx-time=200; apt=96");
            Assert.True(RtpRetransmissionFormat.TryMatch(media, rtx, out RtpRetransmissionFormat format));
            Assert.Equal(new RtpRetransmissionFormat(97, 96), format);
            Assert.False(RtpRetransmissionFormat.TryMatch(media, rtx with { FormatParameters = null }, out _));
            Assert.False(RtpRetransmissionFormat.TryMatch(media, rtx with { ClockRate = 8000 }, out _));
            Assert.False(RtpRetransmissionFormat.TryMatch(media, rtx with { FormatParameters = "apt=98" }, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RtpRetransmissionFormat(96, 96));
        }

        [Fact]
        public void RejectsMalformedOrOversizedRetransmissionsWithoutAdvancing()
        {
            byte[] wire = RtspTestPeer.Packet(0, 0, true, [1]);
            RtpPacketWriter writer = new(97, 43, 52);
            Assert.Throws<ArgumentOutOfRangeException>(() => writer.WriteRetransmission(wire, new byte[14]));
            Assert.Throws<ArgumentException>(() => new RtpPacketWriter(96, 43, 0).WriteRetransmission(wire, new byte[16]));
            wire[0] |= 0x10;
            Assert.Throws<ArgumentException>(() => writer.WriteRetransmission(wire, new byte[16]));
            Assert.Equal(52, writer.NextSequence);
            Assert.Equal(0u, writer.CreateSenderReport(0, 0).PacketCount);
        }

        [Fact]
        public void HistoryRetainsExactBytesAcrossWrapAndEnforcesBothBudgets()
        {
            TimeSpan zero = TimeSpan.Zero;
            TimeSpan second = TimeSpan.FromSeconds(1);
            MediaBufferAllocator allocator = new(4096);
            Assert.Throws<MediaMemoryLimitException>(() => new RtpRetransmissionBuffer(42, 4, 1024, second, zero, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
            using (RtpRetransmissionBuffer history = new(42, 3, 16, second, second / 4, allocator))
            {
                byte[] first = RtspTestPeer.Packet(0, 0, false, [0]);
                Assert.True(history.Store(first, zero));
                first[^1] = 42;
                Assert.False(history.Store(first, zero));
                first[11] = 41;
                Assert.False(history.Store(first, zero));
                byte[] result = new byte[16];
                Assert.Throws<ArgumentException>(() => history.Write(65534, zero, new byte[12], out _));
                Assert.Equal(RtpResendResult.Success, history.Write(65534, zero, result, out int size));
                Assert.Equal(RtspTestPeer.Packet(0, 0, false, [0]), result[..size]);
                Assert.Equal(RtpResendResult.RecentlySent, history.Write(65534, second / 8, result, out _));
                Assert.Equal(RtpResendResult.BudgetExhausted, history.Write(65534, second / 4, result, out _));
                Assert.True(history.Store(RtspTestPeer.Packet(2, 320, false, [2]), second / 2));
                Assert.Equal(RtpResendResult.Unavailable, history.Write(65535, second / 2, result, out _));
                Assert.Equal(RtpResendResult.Success, history.Write(65534, second / 2, result, out _));
                Assert.True(history.Store(RtspTestPeer.Packet(3, 480, false, [3]), second / 2));
                Assert.Equal(RtpResendResult.Unavailable, history.Write(65534, second / 2, result, out _));
                Assert.Equal(RtpResendResult.Success, history.Write(0, second, result, out _));
                Assert.Equal(2, result[12]);
                Assert.Equal(RtpResendResult.Unavailable, history.Write(1, second * 2, result, out _));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void ImmutableHistoryReservesSlotsAndSuppliesPlainOrRtxBytesUntilEviction()
        {
            MediaBufferAllocator parent = new(4096);
            MediaBufferAllocator allocator = parent.CreateScope(1024);
            TimeSpan now = TimeSpan.Zero;
            TimeSpan second = TimeSpan.FromSeconds(1);
            Assert.Throws<MediaMemoryLimitException>(() =>
                RtpRetransmissionBuffer.ForImmutablePackets(42, 8, 128, second, now, allocator));
            Assert.Equal(0, parent.AllocatedBytes);
            byte[] a = RtspTestPeer.Packet(0, 0, false, [1]);
            byte[] b = RtspTestPeer.Packet(1, 160, true, [2]);
            RtpRetransmissionBuffer history = RtpRetransmissionBuffer.ForImmutablePackets(42, 3, 128, second, now, allocator);
            ReadOnlyMemory<byte> claimed;
            using (history)
            {
                long reservation = allocator.AllocatedBytes;
                Assert.True(reservation > 3 * 128);
                Assert.Equal(reservation, parent.AllocatedBytes);
                Assert.Throws<InvalidOperationException>(() => history.Store(a, now));
                Assert.True(history.StoreImmutable(a, now));
                Assert.True(history.StoreImmutable(b, now));
                Assert.False(history.StoreImmutable(a, now));
                Assert.Throws<ArgumentOutOfRangeException>(() => history.StoreImmutable(new byte[129], now));
                byte[] wire = new byte[130];
                Assert.Equal(RtpResendResult.Success, history.ClaimImmutable(65534, now, out claimed));
                Assert.Equal((ReadOnlyMemory<byte>)a, claimed);
                Assert.Equal(RtpResendResult.Success, history.Write(65535, now, wire, out int length, new(97, 64, 3)));
                Assert.True(RtpPacket.TryParse(wire.AsMemory(0, length), out RtpPacket packet));
                Assert.Equal(64u, packet.SynchronizationSource);
                Assert.Equal("FFFF02", Convert.ToHexString(packet.Payload.Span));
                Assert.True(history.StoreImmutable(RtspTestPeer.Packet(7, 0, false, [3]), now));
                Assert.Equal(RtpResendResult.Unavailable, history.Write(65535, now, wire, out _));
                Assert.Equal(reservation, allocator.AllocatedBytes);
            }
            history.Dispose();
            Assert.True(claimed.Span.SequenceEqual(a));
            Assert.Throws<ObjectDisposedException>(() => history.StoreImmutable(b, now));
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Equal(0, parent.AllocatedBytes);
        }

        [Fact]
        public void PendingNacksAreLimitedByAgeAndRemovedByReorderedOriginals()
        {
            MediaBufferAllocator allocator = new(4096);
            ProgressTestContext clock = new();
            using RtpTrackReceiver receiver = new(96, new RtpAudioDepacketizerFactory().Create(
                new(96, MediaKind.Audio, "PCMU", 8000, 1), 0, allocator)!);
            using RtpReorderBuffer reorder = new(receiver, TimeSpan.FromMilliseconds(50), allocator, clock);
            receiver.SetInitialSequence(65534);
            RtpPacket first = new(96, false, 0, 10, 42, new byte[] { 1 });
            Assert.False(reorder.Push(first));
            Assert.Equal(42u, reorder.SynchronizationSource);
            Assert.True(reorder.IsMissing(65534));
            Assert.True(reorder.IsMissing(65535));
            Assert.False(reorder.IsMissing(65533));
            Assert.False(reorder.IsMissing(0));
            Assert.False(reorder.IsMissing(1));
            Assert.False(reorder.Push(first with { Sequence = 65534, SynchronizationSource = 43 }));
            TimeSpan age = TimeSpan.FromMilliseconds(10);
            Span<RtcpNack> requests = stackalloc RtcpNack[2];
            Assert.Equal(0, reorder.GetPendingNacks(requests, age));
            clock.Advance(age);
            Assert.False(reorder.Push(first with { Sequence = 18 }));
            Assert.Equal(1, reorder.GetPendingNacks(requests, age));
            Assert.Equal(new RtcpNack(65534, 1), requests[0]);
            Assert.False(reorder.Push(first with { Sequence = 65535 }));
            clock.Advance(age);
            Assert.Equal(2, reorder.GetPendingNacks(requests, age));
            Assert.Equal(new RtcpNack(65534, 0xfffc), requests[0]);
            Assert.Equal(new RtcpNack(15, 3), requests[1]);
            Assert.False(reorder.IsMissing(65535));
            Assert.True(reorder.IsMissing(17));
            clock.Advance(age * 3);
            Assert.False(reorder.IsMissing(17));
            Assert.Equal(0, reorder.GetPendingNacks(requests));
            Assert.True(reorder.TryRelease());
            receiver.Read()!.Dispose();
        }
    }
}
