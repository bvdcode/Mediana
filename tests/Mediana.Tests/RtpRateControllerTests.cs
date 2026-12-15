// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpRateControllerTests
    {
        [Theory]
        [InlineData(10, 800000, 864000, 0)]
        [InlineData(20, 400000, 340000, 990)]
        [InlineData(8, 1000000, 800000, -198)]
        public void MeasuresTransitChangeAcrossWrapAndSplitReports(int spacing, int delivered, int target, int growth)
        {
            MediaBufferAllocator allocator = new(1 << 17);
            using RtpRateController sender = new(60000, 800000, 1000000, 117, allocator, TimeSpan.FromMilliseconds(2500));
            using RtpTransportRecorder receiver = new(123, 125, allocator);
            TimeSpan origin = TimeSpan.FromMilliseconds((1L << 24) * 64 - 250);
            for (int i = 0; i < 100; ++i)
            {
                ushort number = (ushort)(65520 + i);
                Assert.True(sender.RecordSent(number, 1000, TimeSpan.FromMilliseconds(i * 10)));
                Assert.True(receiver.Record(new(number), origin + TimeSpan.FromMilliseconds(spacing * i)));
            }
            byte[] packet = new byte[40];
            int count = 0;
            RtpRateEstimate estimate = default;
            while (receiver.TryWriteFeedback(9, packet, out int written))
            {
                ++count;
                Assert.True(RtcpPacket.TryRead(packet.AsSpan(0, written), out RtcpPacket message));
                Assert.True(message.TryGetTransportFeedback(out RtcpTransportFeedback feedback));
                bool last = receiver.PendingCount == 0;
                Assert.Equal(last, sender.TryUpdate(feedback, TimeSpan.FromMilliseconds(last ? 2500 : 2200), out estimate));
            }
            Assert.True(count > 1);
            Assert.Equal(target, sender.TargetBitRate);
            Assert.Equal(delivered, estimate.DeliveryBitRate);
            Assert.Equal(100, estimate.ReceivedPackets);
            Assert.Equal(TimeSpan.FromMilliseconds(growth), estimate.QueueGrowth);
        }

        [Fact]
        public void SlowSourceAndBurstsDoNotMasqueradeAsCongestion()
        {
            using RtpRateController sender = new(60000, 800000, 1000000, 32, new(2048));
            RtcpTransportStatus[] statuses = new RtcpTransportStatus[24];
            for (ushort i = 0; i < statuses.Length; i++)
            {
                sender.RecordSent(i, 1000, TimeSpan.FromMilliseconds(200 * (i / 4)));
                statuses[i] = RtcpTransportStatus.WithDelta(i, (short)(i == 0 ? 0 : i % 4 == 0 ? 776 : 8));
            }
            Assert.True(sender.TryUpdate(Report(statuses), TimeSpan.FromMilliseconds(1100), out RtpRateEstimate estimate));
            Assert.Equal(TimeSpan.Zero, estimate.QueueGrowth);
            Assert.Equal(800000, estimate.TargetBitRate);
            Assert.InRange(estimate.DeliveryBitRate!.Value, 180000, 185000);
        }

        [Theory]
        [InlineData(550, true, true)]
        [InlineData(500, true, false)]
        [InlineData(550, false, false)]
        public void OnlyConfirmedDeliveryAboveCongestionRateEnablesFasterUpdates(int bytes, bool timed, bool recovery)
        {
            using RtpRateController sender = new(60000, 800000, 1000000, 64, new(4096));
            ushort sequence = 65520;
            int clock = 0;

            bool Advance(int duration, int size, short spacing, bool timestamps = true)
            {
                RtcpTransportStatus[] statuses = new RtcpTransportStatus[10];
                for (int i = 0; i < statuses.Length; i++, sequence++)
                {
                    Assert.True(sender.RecordSent(sequence, size, TimeSpan.FromMilliseconds(clock + 10 * i)));
                    statuses[i] = timestamps ? RtcpTransportStatus.WithDelta(sequence, spacing) :
                        RtcpTransportStatus.WithoutTime(sequence);
                }
                clock += duration;
                return sender.TryUpdate(Report(statuses, timestamps), TimeSpan.FromMilliseconds(clock), out _);
            }

            Assert.True(Advance(500, 1000, 80));
            Assert.Equal(340000, sender.TargetBitRate);
            for (int i = 0; i < 6; ++i)
            {
                Assert.True(Advance(500, 500, 40));
            }
            int before = sender.TargetBitRate;
            Assert.InRange(before, 428000, 429000);
            Assert.True(Advance(500, bytes, 40, timed));
            double factor = recovery ? 1.08 : Math.Sqrt(1.08);
            Assert.Equal((int)Math.Round(before * factor), sender.TargetBitRate);
            Assert.Equal(recovery, Advance(200, 550, 80));
            if (recovery)
            {
                Assert.Equal(187000, sender.TargetBitRate);
                Assert.False(Advance(200, 250, 40));
            }
        }

        [Theory]
        [InlineData(0, 830000)]
        [InlineData(2, 800000)]
        [InlineData(10, 800000)]
        [InlineData(20, 720000)]
        [InlineData(100, 450000)]
        public void UntimedReportsControlLossWithoutInventingDelays(int losses, int target)
        {
            using RtpRateController sender = new(450000, 800000, 830000, 100, new(4096));
            RtcpTransportStatus[] statuses = new RtcpTransportStatus[100];
            for (ushort i = 0; i < statuses.Length; i++)
            {
                sender.RecordSent(i, 1200, TimeSpan.FromMilliseconds(i * 3));
                statuses[i] = i < losses ? RtcpTransportStatus.Missing(i) : RtcpTransportStatus.WithoutTime(i);
            }
            RtcpTransportFeedback report = Report(statuses, false);
            Assert.True(sender.TryUpdate(report, TimeSpan.FromMilliseconds(500), out RtpRateEstimate rate));
            Assert.Equal(losses, rate.LostPackets);
            Assert.Equal(100 - losses, rate.ReceivedPackets);
            Assert.Null(rate.DeliveryBitRate);
            Assert.Null(rate.QueueGrowth);
            Assert.Equal(target, rate.TargetBitRate);
            Assert.False(sender.TryUpdate(report, TimeSpan.FromSeconds(1), out _));
            Assert.Equal(target, sender.TargetBitRate);
        }

        [Fact]
        public void RapidQueueGrowthReducesTheTargetBeforeTheNormalInterval()
        {
            using RtpRateController sender = new(60000, 1600000, 2500000, 128, new(8192));
            sender.RecordSent(0, 1000, TimeSpan.Zero);
            Assert.False(sender.TryUpdate(Report([RtcpTransportStatus.WithDelta(0, 0)]),
                TimeSpan.FromMilliseconds(50), out _));
            RtcpTransportStatus[] burst = new RtcpTransportStatus[12];
            for (ushort i = 1; i <= burst.Length; ++i)
            {
                sender.RecordSent(i, 1000, TimeSpan.FromMilliseconds(5 * i));
                burst[i - 1] = RtcpTransportStatus.WithDelta(i, 40);
            }
            Assert.True(sender.TryUpdate(Report(burst), TimeSpan.FromMilliseconds(170), out RtpRateEstimate estimate));
            Assert.Equal(800000, estimate.DeliveryBitRate);
            Assert.Equal(680000, estimate.TargetBitRate);
            Assert.Equal(TimeSpan.FromMilliseconds(60), estimate.QueueGrowth);
        }

        [Fact]
        public void SparseReportsKeepTheProbeUntilThereAreEnoughPacketGroups()
        {
            using RtpRateController sender = new(60000, 640000, 1000000, 8, new(4096));
            using RtpTransportRecorder receiver = new(1, 8, new(4096));
            Span<byte> data = stackalloc byte[64];
            RtpRateEstimate estimate = default;
            for (ushort i = 0; i <= 4; ++i)
            {
                sender.RecordSent(i, 1200, TimeSpan.FromMilliseconds(15 * i));
                receiver.Record(new(i), TimeSpan.FromMilliseconds(20 + 60 * i));
                Assert.True(receiver.TryWriteFeedback(2, data, out int written));
                Assert.True(RtcpPacket.TryRead(data[..written], out RtcpPacket packet));
                Assert.True(packet.TryGetTransportFeedback(out RtcpTransportFeedback report));
                Assert.Equal(i == 4, sender.TryUpdate(report, TimeSpan.FromMilliseconds(50 + 60 * i), out estimate));
            }
            Assert.Equal(TimeSpan.FromMilliseconds(180), estimate.QueueGrowth);
            Assert.Equal(160000, estimate.DeliveryBitRate);
            Assert.Equal(136000, estimate.TargetBitRate);
        }

        [Theory]
        [InlineData(1000, true)]
        [InlineData(2000, false)]
        public void SuddenLossAtFlatDelayRequiresThroughputEvidenceForEarlyReduction(int bytes, bool reduce)
        {
            using RtpRateController sender = new(60000, 1600000, 2500000, 64, new(4096));
            sender.RecordSent(0, bytes, TimeSpan.Zero);
            Assert.False(sender.TryUpdate(Report([RtcpTransportStatus.WithDelta(0, 0)]),
                TimeSpan.FromMilliseconds(50), out _));

            RtcpTransportStatus[] statuses = new RtcpTransportStatus[24];
            for (ushort i = 1; i <= statuses.Length; i++)
            {
                sender.RecordSent(i, bytes, TimeSpan.FromMilliseconds(5 * i));
                statuses[i - 1] = i % 2 == 0 ? RtcpTransportStatus.WithDelta(i, 40) : RtcpTransportStatus.Missing(i);
            }
            Assert.Equal(reduce, sender.TryUpdate(Report(statuses), TimeSpan.FromMilliseconds(170), out RtpRateEstimate estimate));
            if (reduce)
            {
                Assert.Equal(0.48, estimate.LossFraction);
                Assert.Equal(800000, estimate.DeliveryBitRate);
                Assert.Equal(TimeSpan.Zero, estimate.QueueGrowth);
                Assert.Equal(680000, estimate.TargetBitRate);
            }
            else
            {
                Assert.Equal(1600000, sender.TargetBitRate);
            }
        }

        [Fact]
        public void ReorderingCountsAllDeliveredBytesEvenWhenTransitSamplesAreOutOfOrder()
        {
            using RtpRateController sender = new(10000, 800000, 1600000, 6, new(2048));
            for (ushort i = 0; i < 5; i++)
            {
                sender.RecordSent(i, 1000, TimeSpan.FromMilliseconds(i * 10));
            }
            RtcpTransportFeedback feedback = Report([RtcpTransportStatus.WithDelta(0, 0),
                RtcpTransportStatus.WithDelta(1, 80), RtcpTransportStatus.WithDelta(2, -40),
                RtcpTransportStatus.WithDelta(3, 80), RtcpTransportStatus.WithDelta(4, 40)]);
            Assert.True(sender.TryUpdate(feedback, TimeSpan.FromMilliseconds(500), out RtpRateEstimate estimate));
            Assert.Equal(800000, estimate.DeliveryBitRate);
            Assert.Equal(5, estimate.ReceivedPackets);
            Assert.Equal(0, estimate.LostPackets);
        }

        [Fact]
        public void PersistentLossAtFlatDelayDrainsASaturatedQueue()
        {
            using RtpRateController sender = new(60000, 880000, 1600000, 64, new(4096));
            for (int index = 0; index < 2; index++)
            {
                RtcpTransportStatus[] statuses = new RtcpTransportStatus[50];
                for (int i = 0; i < statuses.Length; ++i)
                {
                    ushort sequence = (ushort)(index * statuses.Length + i);
                    sender.RecordSent(sequence, 1000, TimeSpan.FromMilliseconds(index * 500 + i * 10));
                    statuses[i] = i is 10 or 30 ? RtcpTransportStatus.Missing(sequence) :
                        RtcpTransportStatus.WithDelta(sequence, (short)(i is 11 or 31 ? 80 : 40));
                }
                Assert.True(sender.TryUpdate(Report(statuses), TimeSpan.FromMilliseconds((index + 1) * 500),
                    out RtpRateEstimate estimate));
                Assert.Equal(TimeSpan.Zero, estimate.QueueGrowth);
                Assert.Equal(0.04, estimate.LossFraction);
                if (index == 0)
                {
                    Assert.Equal(880000, estimate.TargetBitRate);
                }
                else
                {
                    Assert.InRange(estimate.TargetBitRate, 650000, 660000);
                }
            }
        }

        [Fact]
        public void OverlapRepairsOneMissingStatusWithoutCountingTheSamePacketTwice()
        {
            using RtpRateController sender = new(1000, 8000, 16000, 10, new(4096));
            Assert.True(sender.RecordSent(10, 50, TimeSpan.Zero));
            Assert.True(sender.RecordSent(12, 50, TimeSpan.FromMilliseconds(1)));
            Assert.True(sender.RecordSent(11, 50, TimeSpan.FromMilliseconds(2)));
            Assert.False(sender.RecordSent(11, 50, TimeSpan.FromMilliseconds(3)));
            RtcpTransportFeedback first = Report([RtcpTransportStatus.WithDelta(10, 1),
                RtcpTransportStatus.Missing(11), RtcpTransportStatus.WithDelta(12, 5)]);
            Assert.False(sender.TryUpdate(first, TimeSpan.FromMilliseconds(100), out _));
            Assert.False(sender.TryUpdate(first, TimeSpan.FromMilliseconds(200), out _));
            RtcpTransportFeedback second = Report([RtcpTransportStatus.WithDelta(11, 9),
                RtcpTransportStatus.WithDelta(12, -3), RtcpTransportStatus.Missing(13)]);
            Assert.True(sender.TryUpdate(second, TimeSpan.FromMilliseconds(500), out RtpRateEstimate estimate));
            Assert.Equal(3, estimate.ReceivedPackets);
            Assert.Equal(0, estimate.LostPackets);
            Assert.False(sender.TryUpdate(first, TimeSpan.FromSeconds(1), out _));
        }

        [Fact]
        public void LossBeforePriorReductionAndUnknownOrExpiredNumbersCannotReduceAgain()
        {
            using RtpRateController sender = new(1000, 8000, 16000, 4, new(4096));
            for (ushort i = 0; i < 4; i++)
            {
                sender.RecordSent(i, 40, TimeSpan.Zero);
            }
            Assert.True(sender.TryUpdate(Report([RtcpTransportStatus.Missing(0)]), TimeSpan.FromSeconds(1), out _));
            Assert.Equal(4000, sender.TargetBitRate);
            Assert.False(sender.TryUpdate(Report([RtcpTransportStatus.Missing(1)]), TimeSpan.FromSeconds(2), out _));
            Assert.True(sender.RecordSent(7, 50, TimeSpan.FromSeconds(2)));
            Assert.False(sender.RecordSent(3, 50, TimeSpan.FromSeconds(2)));
            Assert.False(sender.TryUpdate(Report([RtcpTransportStatus.Missing(2),
                RtcpTransportStatus.Missing(3), RtcpTransportStatus.Missing(4)]), TimeSpan.FromSeconds(3), out _));
            Assert.Equal(4000, sender.TargetBitRate);
        }

        [Fact]
        public void BurstAndIndividualSendsUseTheSameSlotsAcrossWrapGapsAndEviction()
        {
            using RtpRateController sender = new(60000, 800000, 1000000, 7, new(4096));
            RtpTransmission[] batch = [new(65532, 1000, default), new(65535, 1000, default),
                new(65533, 1000, default), new(65535, 1000, default), new(0, 1000, default)];
            Assert.Equal(4, sender.RecordSent(batch));
            Assert.True(sender.RecordSent(1, 1000, default));
            Assert.Equal(2, sender.RecordSent([new(2, 1000, default), new(3, 1000, default)]));
            Assert.Equal(0, sender.RecordSent(batch));
            RtcpTransportStatus[] statuses = new RtcpTransportStatus[8];
            for (int i = 0; i < statuses.Length; i++)
            {
                statuses[i] = RtcpTransportStatus.WithDelta((ushort)(65532 + i), 40);
            }
            Assert.True(sender.TryUpdate(Report(statuses), TimeSpan.FromMilliseconds(500), out RtpRateEstimate estimate));
            Assert.Equal(6, estimate.ReceivedPackets);
            Assert.Equal(0, estimate.LostPackets);
            Assert.Equal(666666, estimate.DeliveryBitRate);
        }

        [Fact]
        public async Task ConcurrentSourcesCanRecordDisjointSequences()
        {
            using RtpRateController sender = new(60000, 800000, 1000000, 100, new(8192));
            await Parallel.ForAsync(0, 100, (int i, CancellationToken _) =>
            {
                Assert.True(sender.RecordSent((ushort)(65500 + i), 1000, TimeSpan.FromMilliseconds(i)));
                return ValueTask.CompletedTask;
            });
            RtcpTransportStatus[] statuses = new RtcpTransportStatus[100];
            for (int i = 0; i < statuses.Length; ++i)
            {
                statuses[i] = RtcpTransportStatus.WithDelta((ushort)(65500 + i), 4);
            }
            Assert.True(sender.TryUpdate(Report(statuses), TimeSpan.FromSeconds(1), out RtpRateEstimate estimate));
            Assert.Equal(100, estimate.ReceivedPackets);
            Assert.Equal(8000000, estimate.DeliveryBitRate);
        }

        [Fact]
        public void InvalidBurstDoesNotCommitAPrefix()
        {
            using RtpRateController sender = new(1, 2, 3, 7, new(4096));
            RtpTransmission[] invalid = [new(7, 120, default), new(8, 0, default)];
            Assert.Throws<ArgumentOutOfRangeException>(() => sender.RecordSent(invalid));
            Assert.True(sender.RecordSent(7, 120, default));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void HistoryRespectsBudgetClockAndDisposal(bool serial)
        {
            MediaBufferAllocator allocator = new(1024);
            Assert.Throws<MediaMemoryLimitException>(() => new RtpRateController(1, 2, 3, 300, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Throws<ArgumentOutOfRangeException>(() => new RtpRateController(1, 3, 2, 4, allocator));
            using RtpRateController sender = new(1, 2, 3, 4, allocator, singleThreaded: serial);
            Assert.True(allocator.AllocatedBytes > 0);
            sender.RecordSent(3, 12, TimeSpan.Zero);
            Assert.False(sender.TryUpdate(Report([RtcpTransportStatus.WithDelta(3, 1)]), TimeSpan.FromTicks(1), out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => sender.TryUpdate(default, TimeSpan.Zero, out _));
            sender.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Throws<ObjectDisposedException>(() => sender.RecordSent(3, 12, TimeSpan.Zero));
        }

        private static RtcpTransportFeedback Report(RtcpTransportStatus[] statuses, bool timed = true)
        {
            byte[] bytes = new byte[512];
            int size = RtcpTransportFeedback.Write(123, 456, 0, 0, statuses, bytes, timed);
            Assert.True(RtcpPacket.TryRead(bytes.AsSpan(0, size), out RtcpPacket packet));
            Assert.True(packet.TryGetTransportFeedback(out RtcpTransportFeedback report, timed));
            return report;
        }
    }
}
