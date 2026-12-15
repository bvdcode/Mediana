// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtcpReceptionStatisticsTests
    {
        [Fact]
        public void ReportsIntervalAndCumulativeLossAcrossLateArrivalsAndWrap()
        {
            RtcpReceptionStatistics stats = new(42);
            Assert.Null(stats.CurrentReport);
            Assert.False(stats.TryTakeReport(out _));
            stats.RecordPacket(65534, 110, 0);
            stats.RecordPacket(0, 430, 320);
            RtcpReceptionReport first = new(42, 85, 1, 65536, 0, 0, 0);
            Assert.Equal(first, stats.CurrentReport);
            Assert.True(stats.TryTakeReport(out RtcpReceptionReport actual));
            Assert.Equal(first, actual);
            Assert.False(stats.TryTakeReport(out _));

            stats.RecordPacket(65535, 270, 336);
            stats.RecordPacket(1, 590, 480);
            Assert.True(stats.TryTakeReport(out actual));
            Assert.Equal(new RtcpReceptionReport(42, 0, 0, 65537, 21, 0, 0), actual);

            stats.RecordPacket(1, 590, 481);
            Assert.True(stats.TryTakeReport(out actual));
            Assert.Equal(-1, actual.CumulativeLost);
            Assert.Equal(0, actual.FractionLost);
            stats.RecordPacket(3, 910, 800);
            Assert.True(stats.TryTakeReport(out actual));
            Assert.Equal(0, actual.CumulativeLost);
            Assert.Equal(128, actual.FractionLost);
        }

        [Fact]
        public void SenderDelayUsesMonotonicTimeAndOnlyTheSelectedSource()
        {
            ProgressTestContext clock = new();
            RtcpReceptionStatistics stats = new(42, clock);
            RtcpSenderReport sender = new(42, 0xBCDE123456789ABC, 500, 1, 5);
            stats.RecordSenderReport(sender);
            clock.Advance(TimeSpan.FromSeconds(5));
            stats.RecordPacket(4, 500, 40);
            stats.RecordSenderReport(sender with { SynchronizationSource = 43, NtpTimestamp = 1 });
            clock.Advance(TimeSpan.FromMilliseconds(250));
            Assert.Equal(sender, stats.LastSenderReport);
            Assert.True(stats.TryTakeReport(out RtcpReceptionReport report));
            Assert.Equal(0x12345678u, report.LastSenderReport);
            Assert.Equal(0x54000u, report.DelaySinceLastSenderReport);
            clock.Advance(TimeSpan.FromDays(1));
            Assert.Equal(uint.MaxValue, stats.CurrentReport?.DelaySinceLastSenderReport);
        }

        [Fact]
        public void IgnoresAnOutlierAndResetsAfterAConfirmedRestart()
        {
            RtcpReceptionStatistics stats = new(1);
            stats.RecordPacket(42, 0, 77);
            stats.RecordSenderReport(new(1, 1234, 77, 1, 5));
            stats.RecordPacket(12000, 123, 321);
            stats.RecordPacket(43, 160, 237);
            Assert.True(stats.TryTakeReport(out RtcpReceptionReport report));
            Assert.Equal(43u, report.ExtendedHighestSequence);
            Assert.Equal(0u, report.Jitter);
            stats.RecordPacket(11999, 654, 877);
            Assert.False(stats.TryTakeReport(out _));
            stats.RecordPacket(12000, 12345, 888);
            Assert.True(stats.TryTakeReport(out report));
            Assert.Equal(new RtcpReceptionReport(1, 0, 0, 12000, 0, 0, 0), report);
            Assert.Null(stats.LastSenderReport);
        }

        [Fact]
        public void JitterUsesSignedModularDifferencesAtTheHalfCycleBoundary()
        {
            RtcpReceptionStatistics stats = new(0);
            stats.RecordPacket(1, uint.MaxValue - 3, 0);
            stats.RecordPacket(2, 12, 16);
            Assert.Equal(0u, stats.CurrentReport?.Jitter);
            stats.RecordPacket(3, 12, (1u << 31) + 16);
            Assert.Equal(1u << 27, stats.CurrentReport?.Jitter);
            stats.RecordPacket(4, 12, 16);
            Assert.Equal(260046848u, stats.CurrentReport?.Jitter);
        }

        [Fact]
        public void CapsSignedLossWithoutResettingTheExtendedSequence()
        {
            RtcpReceptionStatistics stats = new(77);
            for (uint i = 0; i <= 10000; i++)
            {
                stats.RecordPacket(unchecked((ushort)(i * 1024)), i, i);
            }
            Assert.Equal(new RtcpReceptionReport(77, 255, 8388607, 10240000, 0, 0, 0), stats.CurrentReport);
        }
    }
}
