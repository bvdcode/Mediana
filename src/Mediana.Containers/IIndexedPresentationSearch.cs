// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers
{
    /// <summary>Searches packet timestamps in presentation order without moving cursors or reading payload.
    /// A packet timestamp alone does not imply a decoded frame or a safe restart point.</summary>
    public interface IIndexedPresentationSearch : IIndexedPacketTimingReader
    {
        /// <summary>Returns the earliest packet PTS at or after the target, or null if no packet qualifies.</summary>
        MediaTimestamp? FindPacketTimeAtOrAfter(int streamIndex, MediaTimestamp target,
            CancellationToken cancellationToken = default);
    }
}
