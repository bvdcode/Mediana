// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers
{
    /// <summary>Indexed restart positioning for codecs that reconstruct state from preceding encoded packets.</summary>
    public interface IIndexedPrerollReader : IIndexedContainerReader
    {
        /// <summary>Finds the output packet at or before the target after codec preroll.
        /// Readers can select dependent output packets when their index can position preroll separately.</summary>
        ContainerSeekPoint? FindPrerollOutput(int streamIndex, MediaTimestamp target, long beforePacketIndex,
            CancellationToken cancellationToken = default) => FindSeekPoint(streamIndex, target, beforePacketIndex, cancellationToken);

        /// <summary>Combines codec history with container recovery declarations for an output packet.
        /// Returns the decode start, at or before that packet, without reading encoded media or moving cursors.
        /// History is clamped at the original stream beginning. Unsupported recovery requirements must fail explicitly.</summary>
        ContainerSeekPoint GetPrerollStart(int streamIndex, long outputPacketIndex, int minimumPrecedingPackets,
            CancellationToken cancellationToken = default);
    }
}
