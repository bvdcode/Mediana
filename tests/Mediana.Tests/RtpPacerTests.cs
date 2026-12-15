// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpPacerTests
    {
        [Fact]
        public void CarriesFractionalCreditAcrossVariablePacketsWithoutDrift()
        {
            const int rate = 1234567;
            RtpPacer pacer = new(rate);
            TimeSpan now = TimeSpan.Zero;
            long bytes = 0;
            for (int i = 0; i < 10000; ++i)
            {
                int size = 120 + (i * 301 % 1300);
                if (!pacer.TryReserve(size, now, out TimeSpan delay))
                {
                    now += delay;
                    Assert.True(pacer.TryReserve(size, now, out _));
                }
                Assert.Equal((bytes * 8 * TimeSpan.TicksPerSecond + rate - 1) / rate, now.Ticks);
                bytes += size;
            }
        }

        [Fact]
        public void ChangesChargeElapsedTimeAtOldRateAndCarryOutstandingBytes()
        {
            RtpPacer pacer = new(800000);
            Assert.True(pacer.TryReserve(1000, TimeSpan.Zero, out _));
            pacer.SetBitRate(400000, TimeSpan.FromMilliseconds(4));
            Assert.False(pacer.TryReserve(500, TimeSpan.FromMilliseconds(4), out TimeSpan wait));
            Assert.Equal(TimeSpan.FromMilliseconds(12), wait);
            Assert.True(pacer.TryReserve(500, TimeSpan.FromMilliseconds(16), out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => pacer.SetBitRate(1, TimeSpan.Zero));
            Assert.Equal(400000, pacer.BitRate);
        }

        [Fact]
        public void IdleTimeCannotReleaseAnUnboundedQueue()
        {
            RtpPacer pacer = new(800000, TimeSpan.FromMilliseconds(4));
            TimeSpan now = TimeSpan.MaxValue;
            Assert.True(pacer.TryReserve(200, now, out _));
            Assert.True(pacer.TryReserve(200, now, out _));
            Assert.True(pacer.TryReserve(200, now, out _));
            Assert.False(pacer.TryReserve(200, now, out TimeSpan wait));
            Assert.Equal(TimeSpan.FromMilliseconds(2), wait);
        }
    }
}
