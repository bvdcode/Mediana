// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers
{
    /// <summary>Reads a subrange of the same payload returned by the indexed packet reader without moving its cursors.</summary>
    public interface IIndexedPacketRangeReader : IIndexedPacketPrefixReader
    {
        /// <summary>Returns the packet size, or null if the indexed entry requires additional packet semantics.</summary>
        ValueTask<int?> GetPacketSizeAsync(int streamIndex, long packetIndex, CancellationToken cancellationToken = default);

        /// <summary>Reads up to the destination length, or the remainder of the packet if shorter.</summary>
        ValueTask<int> ReadPacketRangeAtAsync(int streamIndex, long packetIndex, int offset, Memory<byte> destination,
            CancellationToken cancellationToken = default);
    }
}
