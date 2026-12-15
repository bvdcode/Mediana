// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>One transport-wide packet status. A missing packet may still arrive later.</summary>
    public readonly record struct RtcpTransportStatus
    {
        public ushort Sequence { get; }
        public bool Received { get; }

        /// <summary>Signed steps of 250 microseconds since the preceding arrival in sequence order,
        /// or since the reference time for the first arrival. Null for missing packets and untimed reports.</summary>
        public short? DeltaTicks { get; }

        internal int Symbol => !Received ? 0 : DeltaTicks is < 0 or > byte.MaxValue ? 2 : 1;

        private RtcpTransportStatus(ushort sequence, bool received, short? delta)
        {
            Sequence = sequence;
            Received = received;
            DeltaTicks = delta;
        }

        public static RtcpTransportStatus Missing(ushort sequence) => new(sequence, false, null);
        public static RtcpTransportStatus WithDelta(ushort sequence, short deltaTicks) => new(sequence, true, deltaTicks);
        public static RtcpTransportStatus WithoutTime(ushort sequence) => new(sequence, true, null);
    }
}
