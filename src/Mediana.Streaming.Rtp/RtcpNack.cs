// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>One Generic NACK entry. Bit zero denotes the packet immediately after PacketId.</summary>
    public readonly record struct RtcpNack(ushort PacketId, ushort Bitmask = 0)
    {
        public bool Contains(ushort sequence)
        {
            int delta = unchecked((ushort)(sequence - PacketId));
            return delta == 0 || delta <= 16 && (Bitmask & (1 << (delta - 1))) != 0;
        }

        /// <summary>Packs missing sequence numbers in transmission order, including rollover, into PID/BLP pairs.</summary>
        public static int Pack(ReadOnlySpan<ushort> missing, Span<RtcpNack> entries)
        {
            int count = 0;
            foreach (ushort sequence in missing)
            {
                if (!TryAppend(sequence, entries, ref count))
                {
                    throw new ArgumentException("The destination cannot hold all NACK entries.", nameof(entries));
                }
            }
            return count;
        }

        internal static bool TryAppend(ushort sequence, Span<RtcpNack> entries, ref int count)
        {
            if (count != 0)
            {
                ref RtcpNack last = ref entries[count - 1];
                int delta = unchecked((ushort)(sequence - last.PacketId));
                if (delta == 0)
                {
                    return true;
                }
                if (delta <= 16)
                {
                    last = new(last.PacketId, (ushort)(last.Bitmask | (1 << (delta - 1))));
                    return true;
                }
            }
            if (count == entries.Length)
            {
                return false;
            }
            entries[count++] = new(sequence);
            return true;
        }
    }
}
