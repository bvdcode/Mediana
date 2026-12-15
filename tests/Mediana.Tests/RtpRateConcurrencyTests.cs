// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpRateConcurrencyTests
    {
        private const int Groups = 132;
        private const int GroupSize = 512;
        private const int PacketBytes = 100;

        [Fact]
        public async Task FeedbackForPreviousGroupOverlapsDuplicateSingleAndBurstSends()
        {
            using CountingMemoryPool pool = new();
            MediaBufferAllocator allocator = new(1 << 16, pool);
            using (RtpRateController controller = new(60000, 800000, 1600000, 2 * GroupSize, allocator))
            {
                for (int group = 0; group < Groups; group++)
                {
                    int first = group * GroupSize;
                    RtpTransmission[] packets = CreateGroup(first);
                    Task<int> burst = Task.Run(() => controller.RecordSent(packets));
                    Task<int> singles = Task.Run(() => RecordIndividually(controller, packets));
                    if (first > 0)
                    {
                        VerifyFeedback(controller, first - GroupSize);
                    }
                    int[] accepted = await Task.WhenAll(burst, singles);
                    Assert.Equal(GroupSize, accepted.Sum());
                }
                VerifyFeedback(controller, (Groups - 1) * GroupSize);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Equal(1, pool.Returns);
        }

        [Fact]
        public void PoolReturnCanObserveDisposedHistory()
        {
            using TestMemoryPool pool = new(4096);
            MediaBufferAllocator allocator = new(4096, pool);
            using RtpRateController controller = new(60000, 800000, 1600000, 100, allocator);
            Assert.True(controller.RecordSent(1, PacketBytes, default));
            pool.OnReturn = () => Assert.Throws<ObjectDisposedException>(() => controller.RecordSent(2, PacketBytes, default));
            controller.Dispose();
            Assert.Equal(1, pool.Returns);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ConcurrentDisposalInvalidatesAllAccessAndReturnsHistoryOnce()
        {
            using CountingMemoryPool pool = new();
            MediaBufferAllocator allocator = new(1 << 16, pool);
            RtpTransmission[] packets = CreateGroup(0);
            for (int trial = 0; trial < 32; trial++)
            {
                using RtpRateController controller = new(60000, 800000, 1600000, GroupSize, allocator);
                Task<Exception?> burst = Task.Run<Exception?>(() => Record.Exception(() => { controller.RecordSent(packets); }));
                Task<Exception?> singles = Task.Run<Exception?>(() => Record.Exception(() => { RecordIndividually(controller, packets); }));
                Task release = Task.Run(controller.Dispose);
                controller.Dispose();
                await Task.WhenAll(burst, singles, release);
                Assert.True(await burst is null or ObjectDisposedException);
                Assert.True(await singles is null or ObjectDisposedException);
                Assert.Throws<ObjectDisposedException>(() => controller.RecordSent(packets));
                Assert.Throws<ObjectDisposedException>(() => controller.TryUpdate(default, default, out _));
                Assert.Equal(0, allocator.AllocatedBytes);
                Assert.Equal(trial + 1, pool.Returns);
            }
        }

        private static RtpTransmission[] CreateGroup(int first)
        {
            RtpTransmission[] packets = new RtpTransmission[GroupSize];
            for (int i = 0; i < GroupSize; i++)
            {
                packets[i] = new((ushort)(first + i), PacketBytes, TimeSpan.FromMilliseconds(first + i));
            }
            return packets;
        }

        private static int RecordIndividually(RtpRateController controller, RtpTransmission[] packets)
        {
            int accepted = 0;
            foreach (RtpTransmission packet in packets)
            {
                if (controller.RecordSent(packet.Sequence, packet.Bytes, packet.SentAt))
                {
                    accepted++;
                }
            }
            return accepted;
        }

        private static void VerifyFeedback(RtpRateController controller, int first)
        {
            RtcpTransportStatus[] statuses = new RtcpTransportStatus[GroupSize];
            for (int i = 0; i < GroupSize; ++i)
            {
                statuses[i] = RtcpTransportStatus.WithDelta((ushort)(first + i), 4);
            }
            Span<byte> buffer = stackalloc byte[1024];
            int size = RtcpTransportFeedback.Write(1, 2, 0, 0, statuses, buffer);
            Assert.True(RtcpPacket.TryRead(buffer[..size], out RtcpPacket packet));
            Assert.True(packet.TryGetTransportFeedback(out RtcpTransportFeedback report));
            Assert.True(controller.TryUpdate(report, TimeSpan.FromMilliseconds(first + GroupSize), out RtpRateEstimate result));
            Assert.Equal(GroupSize, result.ReceivedPackets);
            Assert.Equal(0, result.LostPackets);
            Assert.Equal(800000, result.DeliveryBitRate);
        }
    }
}
