// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>Optional transport-wide-cc-02 request ending at the current packet. Zero requests no feedback.</summary>
    public readonly record struct RtpTransportFeedbackRequest
    {
        internal ushort Value { get; }
        public int SequenceCount => Value & 0x7fff;
        public bool IncludeTimestamps => (Value & 0x8000) != 0;

        public RtpTransportFeedbackRequest(int sequenceCount, bool includeTimestamps)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(sequenceCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(sequenceCount, 0x7fff);
            Value = (ushort)(sequenceCount | (includeTimestamps ? 0x8000 : 0));
        }

        internal RtpTransportFeedbackRequest(ushort value) => Value = value;
    }
}
