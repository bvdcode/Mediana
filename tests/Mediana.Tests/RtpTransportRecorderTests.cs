// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpTransportRecorderTests
    {
        [Fact]
        public void TracksReorderingWrapDuplicateAndLateRepairAcrossFeedbackIntervals()
        {
            MediaBufferAllocator allocator = new(512);
            using RtpTransportRecorder recorder = new(67, 7, allocator, initialFeedbackCount: 255);
            Assert.True(recorder.Record(new(65534), TimeSpan.FromMilliseconds(63.75)));
            Assert.True(recorder.Record(new(0), TimeSpan.FromMilliseconds(65)));
            Assert.True(recorder.Record(new(65535), TimeSpan.FromMilliseconds(66)));
            Assert.False(recorder.Record(new(0), TimeSpan.FromMilliseconds(70)));
            Assert.True(recorder.Record(new(2), TimeSpan.FromMilliseconds(120)));
            byte[] bytes = new byte[256];
            Assert.True(recorder.TryWriteFeedback(68, bytes, out int size));
            RtcpTransportFeedback report = Read(bytes.AsSpan(0, size));
            Assert.Equal(255, report.FeedbackCount);
            Assert.Equal(0u, report.ReferenceTime);
            Assert.Equal(0, recorder.NextFeedbackCount);
            Assert.Equal(0, recorder.PendingCount);
            Assert.Equal(5, report.StatusCount);
            short?[] expected = [255, 9, -4, null, 220];
            int i = 0;
            foreach (RtcpTransportStatus status in report)
            {
                Assert.Equal(expected[i++], status.DeltaTicks);
            }
            Assert.True(recorder.Record(new(1), TimeSpan.FromMilliseconds(125)));
            Assert.True(recorder.TryWriteFeedback(68, bytes, out size));
            report = Read(bytes.AsSpan(0, size));
            Assert.Equal(0, report.FeedbackCount);
            Assert.Equal(1, report.StatusCount);
            Assert.Equal(1, report.BaseSequence);
            Assert.True(recorder.Record(new(4), TimeSpan.FromMilliseconds(129)));
            Assert.True(recorder.TryWriteFeedback(68, bytes, out size));
            report = Read(bytes.AsSpan(0, size));
            Assert.Equal(3, report.BaseSequence);
            Assert.Equal(2, report.StatusCount);
            Assert.False(recorder.TryWriteFeedback(68, bytes, out _));
        }

        [Theory]
        [InlineData(24)]
        [InlineData(29)]
        [InlineData(65)]
        [InlineData(1200)]
        public void SplitsByDatagramAndTimeWithoutDriftOrLostPositions(int size)
        {
            MediaBufferAllocator allocator = new(64 * 1024);
            using RtpTransportRecorder recorder = new(8, 2000, allocator);
            byte[] bytes = new byte[size];
            const int first = 64700;
            const long wrap = (1L << 24) * 640000;
            static long Ticks(int i) => wrap - 640000 + 1377L * i + (i >= 995 ? 90000000 : 0);
            for (int i = 0; i < 2000; i++)
            {
                if (i % 29 != 3)
                {
                    recorder.Record(new(unchecked((ushort)(first + i))), TimeSpan.FromTicks(Ticks(i)));
                }
            }
            Assert.Equal(2000, recorder.PendingCount);
            Assert.Throws<ArgumentOutOfRangeException>(() => recorder.TryWriteFeedback(4, new byte[23], out _));
            Assert.Equal(2000, recorder.PendingCount);
            int seen = 0;
            int count = 0;
            while (recorder.TryWriteFeedback(4, bytes, out int written))
            {
                Assert.InRange(written, 24, size);
                RtcpTransportFeedback report = Read(bytes.AsSpan(0, written));
                Assert.Equal(unchecked((byte)count++), report.FeedbackCount);
                long ticks = report.ReferenceTime * 640000L;
                foreach (RtcpTransportStatus status in report)
                {
                    Assert.Equal(unchecked((ushort)(first + seen)), status.Sequence);
                    Assert.Equal(seen % 29 != 3, status.Received);
                    if (status.Received)
                    {
                        ticks += status.DeltaTicks!.Value * 2500L;
                        long difference = ticks - Ticks(seen);
                        if (difference < -wrap / 2)
                        {
                            difference += wrap;
                        }
                        Assert.InRange(difference, -1250, 1250);
                    }
                    seen++;
                }
                Assert.Equal(2000 - seen, recorder.PendingCount);
            }
            Assert.True(count >= 2);
            Assert.Equal(2000, seen);
            Assert.Equal(0, recorder.UnavailableCount);
        }

        [Fact]
        public void ChargesHistoryAndScratchSpaceAndCountsOnlyEvictedUnreportedPositions()
        {
            MediaBufferAllocator allocator = new(1024);
            Assert.Throws<MediaMemoryLimitException>(() => new RtpTransportRecorder(1, 1024, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
            using (RtpTransportRecorder recorder = new(1, 5, allocator))
            {
                Assert.True(allocator.AllocatedBytes >= 5 * sizeof(long));
                recorder.Record(new(10), TimeSpan.Zero);
                recorder.Record(new(12), TimeSpan.Zero);
                recorder.Record(new(17), TimeSpan.Zero);
                Assert.Equal(3, recorder.UnavailableCount);
                Assert.False(recorder.Record(new(12), TimeSpan.Zero));
                Assert.True(recorder.Record(new(13), TimeSpan.Zero));
                byte[] bytes = new byte[512];
                Assert.True(recorder.TryWriteFeedback(2, bytes, out int size));
                RtcpTransportFeedback report = Read(bytes.AsSpan(0, size));
                Assert.Equal(13, report.BaseSequence);
                Assert.Equal(5, report.StatusCount);
                foreach (RtcpTransportStatus status in report)
                {
                    Assert.Equal(status.Sequence is 13 or 17, status.Received);
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RecordsInterleavedSourcesAndRespondsOnlyToTheRequestedRange(bool timed)
        {
            MediaBufferAllocator allocator = new(4096);
            RtpTransportSequenceWriter transport = new(4, 600);
            RtpPacketWriter video = new(96, 30, 100) { Transport = transport };
            RtpPacketWriter audio = new(97, 40, 800) { Transport = transport };
            using RtpTransportRecorder recorder = new(5, 40, allocator, onRequest: true);
            byte[] data = new byte[1200];
            for (int i = 0; i < 12; i++)
            {
                Assert.False(recorder.TryWriteFeedback(30, data, out _));
                RtpPacketWriter writer = i % 2 == 0 ? video : audio;
                if (i is 0 or 11)
                {
                    writer.NextFeedbackRequest = new(i == 0 ? 0 : 8, timed);
                }
                int size = writer.WritePacket([3, 4], (uint)i, false, data);
                Assert.True(RtpPacket.TryParse(data.AsMemory(0, size), out RtpPacket packet));
                if (i != 7)
                {
                    Assert.True(recorder.Record(packet, 4, TimeSpan.FromMilliseconds(i)));
                }
            }
            Assert.Equal(8, recorder.PendingCount);
            Assert.Throws<InvalidOperationException>(() => recorder.Record(new(612), TimeSpan.FromMilliseconds(12)));
            Assert.True(recorder.TryWriteFeedback(40, data, out int written));
            RtcpTransportFeedback report = Read(data.AsSpan(0, written), timed);
            Assert.Equal(604, report.BaseSequence);
            Assert.Equal(8, report.StatusCount);
            foreach (RtcpTransportStatus status in report)
            {
                Assert.Equal(status.Sequence != 607, status.Received);
                Assert.Equal(timed && status.Received, status.DeltaTicks.HasValue);
            }
            Assert.False(recorder.TryWriteFeedback(40, data, out _));
        }

        private static RtcpTransportFeedback Read(ReadOnlySpan<byte> wire, bool timed = true)
        {
            Assert.True(RtcpPacket.TryRead(wire, out RtcpPacket packet));
            Assert.Equal(wire.Length, packet.Length);
            Assert.True(packet.TryGetTransportFeedback(out RtcpTransportFeedback report, timed));
            return report;
        }
    }
}
