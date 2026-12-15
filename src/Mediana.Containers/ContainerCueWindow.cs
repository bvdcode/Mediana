// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers
{
    /// <summary>The requested video packet range in a local multi-track index. Other packets are available for preroll.</summary>
    public class ContainerCueWindow(IIndexedPacketTimingReader reader, int firstVideoPacket, int videoPacketCount) : IAsyncDisposable
    {
        public IIndexedPacketTimingReader Reader { get; } = reader;
        public int FirstVideoPacket { get; } = firstVideoPacket;
        public int VideoPacketCount { get; } = videoPacketCount;

        public ValueTask DisposeAsync()
        {
            GC.SuppressFinalize(this);
            return Reader.DisposeAsync();
        }
    }
}
