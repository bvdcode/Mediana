// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Promotes exclusive access to a shared lock permanently at the first overlap.</summary>
    internal class RtpHistoryGate
    {
        private const int Idle = 0;
        private const int Busy = 1;
        private const int Shared = 2;
        private readonly Lock gate = new();
        private volatile bool contended;
        private int state;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryEnterExclusive() => !contended && Interlocked.CompareExchange(ref state, Busy, Idle) == Idle;

        public RtpHistoryScope Enter()
        {
            if (TryEnterExclusive())
            {
                return new(this);
            }
            return new(EnterShared());
        }

        public Lock.Scope EnterShared()
        {
            if (Volatile.Read(ref state) != Shared)
            {
                Promote();
            }
            return gate.EnterScope();
        }

        public void Promote()
        {
            // A caller already past the flag must still claim Idle. Changing Idle
            // permanently to Shared excludes that caller once the current owner exits.
            contended = true;
            SpinWait spin = default;
            while (Interlocked.CompareExchange(ref state, Shared, Idle) == Busy)
            {
                spin.SpinOnce();
            }
        }

        internal void ReleaseExclusive() => Volatile.Write(ref state, Idle);
    }
}
