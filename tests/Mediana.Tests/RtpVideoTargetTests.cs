// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpVideoTargetTests
    {
        [Fact]
        public void PreservesExactCadenceOrReducesItAfterReservingOtherTraffic()
        {
            FrameRate source = new(30000, 1001);
            FrameRate minimum = new(10, 1);
            Assert.True(RtpVideoTarget.TryAllocate(1200000, 120000, 30000, minimum, source, out RtpVideoTarget full));
            Assert.Equal(1080000, full.BitRate);
            Assert.Equal(source, full.FrameRate);
            Assert.True(RtpVideoTarget.TryAllocate(735000, 120000, 30000, minimum, source, out RtpVideoTarget reduced));
            Assert.Equal(615000, reduced.BitRate);
            Assert.Equal(new FrameRate(41, 2), reduced.FrameRate);
            Assert.True(RtpVideoTarget.TryAllocate(420000, 120000, 30000, minimum, source, out RtpVideoTarget last));
            Assert.Equal(minimum, last.FrameRate);
            Assert.False(RtpVideoTarget.TryAllocate(419999, 120000, 30000, minimum, source, out _));
            Assert.False(RtpVideoTarget.TryAllocate(100000, 120000, 30000, minimum, source, out _));
        }

        [Fact]
        public void ComparesLargeRatiosExactlyAndRejectsReversedBounds()
        {
            FrameRate below = new(Int128.MaxValue - 1, Int128.MaxValue);
            FrameRate above = new(Int128.MaxValue, Int128.MaxValue - 1);
            Assert.True(RtpVideoTarget.TryAllocate(1, 0, 1, below, above, out RtpVideoTarget target));
            Assert.Equal(new FrameRate(1, 1), target.FrameRate);
            Assert.Throws<ArgumentOutOfRangeException>(() => RtpVideoTarget.TryAllocate(1, 0, 1, above, below, out _));
        }
    }
}
