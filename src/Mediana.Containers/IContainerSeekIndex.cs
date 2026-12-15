// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Containers
{
    /// <summary>Lightweight declarations and deferred packet indexing for an immutable borrowed source.
    /// Packet-derived codec configuration can be absent until a window is opened. Operations must not overlap.
    /// Returned readers own their local packet indexes and preserve the container timeline. They may contain
    /// preroll and following packets. Inspect restart candidates before decoding and select the requested interval.</summary>
    public interface IContainerSeekIndex : IAsyncDisposable
    {
        ContainerInfo Info { get; }
        IReadOnlyList<EncodedStreamInfo> Streams { get; }

        /// <summary>Index the video around an absolute presentation interval. Other tracks may be absent.
        /// Packet indices begin at zero within the returned reader, not within the original file.</summary>
        ValueTask<IIndexedPacketTimingReader> OpenVideoWindowAsync(int streamIndex, MediaTimeRange interval,
            CancellationToken cancellationToken = default);

        /// <summary>Materialize a complete packet index from the retained container directory.</summary>
        ValueTask<IIndexedPacketTimingReader> OpenFullAsync(CancellationToken cancellationToken = default);
    }
}
