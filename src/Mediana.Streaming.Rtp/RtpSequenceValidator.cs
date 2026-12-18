// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>RFC 3550 Appendix A.1 sequence checks for an established source.</summary>
    internal struct RtpSequenceValidator
    {
        private const int MaxDropout = 3000;
        private const int MaxMisorder = 100;
        private ushort? restartSequence;
        private uint restartSource;

        public bool TryAcceptForReordering(ushort sequence, ushort expected)
        {
            int gap = unchecked((ushort)(sequence - expected));
            if (gap is 0 or >= MaxDropout - 1)
            {
                return false;
            }
            restartSequence = null;
            return true;
        }

        public bool TryAdvance(ushort sequence, long previous, uint source, out int steps, out bool restarted)
        {
            int delta = unchecked((ushort)(sequence - previous));
            steps = delta < MaxDropout ? delta : 0;
            restarted = false;
            if (delta is >= MaxDropout and <= 65536 - MaxMisorder)
            {
                if (sequence != restartSequence || source != restartSource)
                {
                    restartSequence = unchecked((ushort)(sequence + 1));
                    restartSource = source;
                    return false;
                }
                restarted = true;
            }
            restartSequence = null;
            return true;
        }
    }
}
