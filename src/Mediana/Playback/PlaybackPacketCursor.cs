// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;

namespace Mediana
{
    internal class PlaybackPacketCursor(PlaybackPacketRouter router, ContainerInfo info, EncodedStreamInfo stream)
        : IContainerReader
    {
        public ContainerInfo Info => info;
        public IReadOnlyList<EncodedStreamInfo> Streams { get; } = [stream];

        public ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default) =>
            router.ReadAsync(stream.StreamIndex, cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
