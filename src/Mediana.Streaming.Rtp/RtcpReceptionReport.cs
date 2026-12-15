// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>One reception report block. Fraction lost uses units of 1/256, jitter uses RTP ticks
    /// and the last sender report and delay use units of 1/65536 second.</summary>
    public readonly record struct RtcpReceptionReport(
        uint SynchronizationSource, byte FractionLost, int CumulativeLost, uint ExtendedHighestSequence,
        uint Jitter, uint LastSenderReport, uint DelaySinceLastSenderReport)
    {
        internal const int Bytes = 24;
        internal const int MinLost = -(1 << 23);
        internal const int MaxLost = (1 << 23) - 1;

        internal static RtcpReceptionReport Read(ReadOnlySpan<byte> data) => new(
            BinaryPrimitives.ReadUInt32BigEndian(data), data[4],
            (BinaryPrimitives.ReadInt32BigEndian(data[4..]) << 8) >> 8,
            BinaryPrimitives.ReadUInt32BigEndian(data[8..]), BinaryPrimitives.ReadUInt32BigEndian(data[12..]),
            BinaryPrimitives.ReadUInt32BigEndian(data[16..]), BinaryPrimitives.ReadUInt32BigEndian(data[20..]));

        internal void Write(Span<byte> data)
        {
            if (CumulativeLost is < MinLost or > MaxLost)
            {
                throw new ArgumentOutOfRangeException(nameof(CumulativeLost));
            }
            BinaryPrimitives.WriteUInt32BigEndian(data, SynchronizationSource);
            BinaryPrimitives.WriteInt32BigEndian(data[4..], CumulativeLost);
            data[4] = FractionLost;
            BinaryPrimitives.WriteUInt32BigEndian(data[8..], ExtendedHighestSequence);
            BinaryPrimitives.WriteUInt32BigEndian(data[12..], Jitter);
            BinaryPrimitives.WriteUInt32BigEndian(data[16..], LastSenderReport);
            BinaryPrimitives.WriteUInt32BigEndian(data[20..], DelaySinceLastSenderReport);
        }
    }
}
