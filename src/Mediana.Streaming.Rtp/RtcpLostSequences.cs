// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Enumerates requested RTP sequences in wire order across all Generic NACK entries.</summary>
    public ref struct RtcpLostSequences
    {
        private ReadOnlySpan<byte> entries;
        private ushort first;
        private uint remaining;

        internal RtcpLostSequences(ReadOnlySpan<byte> entries) => this.entries = entries;

        public readonly RtcpLostSequences GetEnumerator() => this;
        public ushort Current { get; private set; }

        public bool MoveNext()
        {
            if (remaining == 0)
            {
                if (entries.IsEmpty)
                {
                    return false;
                }
                uint block = BinaryPrimitives.ReadUInt32BigEndian(entries);
                entries = entries[4..];
                first = (ushort)(block >> 16);
                remaining = (block & 0xffff) << 1 | 1;
            }
            Current = unchecked((ushort)(first + BitOperations.TrailingZeroCount(remaining)));
            remaining &= remaining - 1;
            return true;
        }
    }
}
