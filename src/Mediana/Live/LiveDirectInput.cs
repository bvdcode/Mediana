// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;

namespace Mediana
{
    /// <summary>Borrows the sequential cursor for one decoder. The pipeline discards packets from other tracks.</summary>
    internal class LiveDirectInput(ContainerSession source, int streamIndex) : ILivePacketInput
    {
        private long received;

        public ContainerInfo Info => source.Info;
        public IReadOnlyList<EncodedStreamInfo> Streams => source.Streams;
        public long Received => Interlocked.Read(ref received);

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            MediaPacket? packet = await source.ReadPacketAsync(cancellationToken).ConfigureAwait(false);
            if (packet?.StreamIndex == streamIndex)
            {
                Interlocked.Increment(ref received);
            }
            return packet;
        }

        public void Dispose() => GC.SuppressFinalize(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
