// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Containers
{
    /// <summary>Sparse video restart candidates on the container presentation clock.
    /// The index borrows an immutable source. Requests and disposal must not overlap.
    /// A cue is a location hint, not proof of codec independence.</summary>
    public interface IContainerCueIndex : IAsyncDisposable
    {
        IReadOnlyList<EncodedStreamInfo> Streams { get; }
        int VideoStreamIndex { get; }
        int Count { get; }
        MediaTimestamp End { get; }
        MediaTimestamp GetTime(int cue);

        /// <summary>Byte extent of the source window for [first, exclusive), including interleaving
        /// and preroll. Uses the in-memory index only. Null when positions are unavailable.
        /// Includes other tracks and container data, so this is not an output size.</summary>
        ContainerCueExtent? GetByteExtent(int first, int exclusive) => null;

        /// <summary>Materialize [first, exclusive) and surrounding packets for decoder preroll.
        /// The returned window owns the local packet index. Passing Count as exclusive selects through EOF.</summary>
        ValueTask<ContainerCueWindow> OpenWindowAsync(int first, int exclusive, CancellationToken cancellationToken = default);
    }
}
