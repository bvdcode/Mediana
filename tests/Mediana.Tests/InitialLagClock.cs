// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    internal class InitialLagClock : TimeProvider
    {
        private long ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        // The first few queued packets age, then the consumer catches up.
        public override long GetTimestamp() => Math.Min(Interlocked.Increment(ref ticks), 6);
    }
}
