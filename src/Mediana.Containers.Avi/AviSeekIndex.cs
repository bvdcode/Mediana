// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Containers.Avi
{
    internal class AviSeekIndex(AviReader directory) : IContainerSeekIndex
    {
        public ContainerInfo Info => directory.Info;
        public IReadOnlyList<EncodedStreamInfo> Streams => directory.Streams;

        public ValueTask<IIndexedPacketTimingReader> OpenVideoWindowAsync(int streamIndex, MediaTimeRange interval,
            CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(streamIndex, Streams.Count);
            if (Streams[streamIndex].Kind != MediaKind.Video || interval.Duration.Value <= 0)
            {
                throw new ArgumentException("A video window requires a video track and a positive interval.");
            }
            return directory.OpenIndexedViewAsync(streamIndex, interval, cancellationToken);
        }

        public ValueTask<IIndexedPacketTimingReader> OpenFullAsync(CancellationToken cancellationToken = default) =>
            directory.OpenIndexedViewAsync(null, default, cancellationToken);

        public ValueTask DisposeAsync() => directory.DisposeAsync();
    }
}
