// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>Schedules a shared RTP transport from a monotonic clock without owning the
    /// packet queue. Use sequentially on the sending thread. Idle credit is bounded by the burst
    /// interval, plus one datagram to allow packets larger than a single interval.</summary>
    public class RtpPacer
    {
        private const long UnitsPerByte = 8 * TimeSpan.TicksPerSecond;
        private readonly long burstTicks;
        private long previous;
        private Int128 credit;

        public int BitRate { get; private set; }

        public RtpPacer(int bitRate, TimeSpan? burstInterval = null)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bitRate);
            burstTicks = (burstInterval ?? TimeSpan.FromMilliseconds(5)).Ticks;
            ArgumentOutOfRangeException.ThrowIfNegative(burstTicks, nameof(burstInterval));
            BitRate = bitRate;
        }

        /// <summary>Applies the old rate up to now. Outstanding bytes remain due at the new rate.</summary>
        public void SetBitRate(int bitsPerSecond, TimeSpan now)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bitsPerSecond);
            Advance(now);
            BitRate = bitsPerSecond;
            credit = Int128.Min(credit, (Int128)burstTicks * BitRate);
        }

        /// <summary>Reserves bytes for immediate transmission or returns the time to wait before retrying.
        /// A negative balance never reserves another datagram.</summary>
        public bool TryReserve(int bytes, TimeSpan now, out TimeSpan delay)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(bytes, RtpPacket.FixedHeaderBytes);
            Advance(now);
            if (credit < 0)
            {
                delay = TimeSpan.FromTicks((long)((BitRate - 1 - credit) / BitRate));
                return false;
            }
            credit -= bytes * UnitsPerByte;
            delay = TimeSpan.Zero;
            return true;
        }

        private void Advance(TimeSpan now)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(now.Ticks, previous, nameof(now));
            long elapsed = now.Ticks - previous;
            previous = now.Ticks;
            credit = Int128.Min(credit + (Int128)elapsed * BitRate, (Int128)burstTicks * BitRate);
        }
    }
}
