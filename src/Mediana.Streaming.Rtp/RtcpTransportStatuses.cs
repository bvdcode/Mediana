// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Enumerates a validated transport feedback report in sequence order without expanding the chunks.</summary>
    public ref struct RtcpTransportStatuses
    {
        private ReadOnlySpan<byte> chunks;
        private ReadOnlySpan<byte> deltas;
        private ushort sequence;
        private int remaining;
        private int chunk;
        private int index;
        private int count;

        internal RtcpTransportStatuses(ReadOnlySpan<byte> chunks, ReadOnlySpan<byte> deltas, ushort first, int length)
        {
            this.chunks = chunks;
            this.deltas = deltas;
            sequence = first;
            remaining = length;
        }

        public RtcpTransportStatus Current { get; private set; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext()
        {
            if (remaining == 0)
            {
                return false;
            }
            if (index == count)
            {
                chunk = BinaryPrimitives.ReadUInt16BigEndian(chunks);
                chunks = chunks[2..];
                count = RtcpTransportChunk.Count(chunk);
                index = 0;
            }
            int symbol = RtcpTransportChunk.Symbol(chunk, index++);
            if (symbol == 0)
            {
                Current = RtcpTransportStatus.Missing(sequence);
            }
            else if (deltas.IsEmpty)
            {
                Current = RtcpTransportStatus.WithoutTime(sequence);
            }
            else
            {
                short ticks = symbol == 1 ? deltas[0] : BinaryPrimitives.ReadInt16BigEndian(deltas);
                Current = RtcpTransportStatus.WithDelta(sequence, ticks);
                deltas = deltas[symbol..];
            }
            sequence = unchecked((ushort)(sequence + 1));
            remaining--;
            return true;
        }
    }
}
