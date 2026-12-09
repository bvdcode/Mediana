// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Matroska
{
    public partial class MatroskaReader : IIndexedPacketRangeReader
    {
        public ValueTask<int> ReadPacketPrefixAtAsync(int streamIndex, long packetIndex, Memory<byte> destination,
            CancellationToken cancellationToken = default) =>
            ReadPacketRangeAtAsync(streamIndex, packetIndex, 0, destination, cancellationToken);

        public async ValueTask<int?> GetPacketSizeAsync(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return await packets.GetPacketSizeAsync(streamIndex, packetIndex, cancellationToken).ConfigureAwait(false);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<int> ReadPacketRangeAtAsync(int streamIndex, long packetIndex, int offset, Memory<byte> destination,
            CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return await packets.ReadRangeAtAsync(streamIndex, packetIndex, offset, destination, cancellationToken).ConfigureAwait(false);
            }
            finally { Volatile.Write(ref busy, 0); }
        }
    }
}
