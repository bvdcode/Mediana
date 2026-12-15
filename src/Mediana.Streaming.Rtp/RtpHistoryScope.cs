// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal ref struct RtpHistoryScope
    {
        private readonly RtpHistoryGate? owner;
        private Lock.Scope shared;

        internal RtpHistoryScope(RtpHistoryGate owner) => this.owner = owner;

        internal RtpHistoryScope(Lock.Scope shared) => this.shared = shared;

        public void Dispose()
        {
            if (owner is null)
            {
                shared.Dispose();
            }
            else
            {
                owner.ReleaseExclusive();
            }
        }
    }
}
