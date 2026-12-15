// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        public ValueTask<int?> GetPacketSizeAsync(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureReadable();
                cancellationToken.ThrowIfCancellationRequested();
                return ValueTask.FromResult<int?>(Track(streamIndex).Packets[packetIndex].Length);
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public ValueTask<int> ReadPacketPrefixAtAsync(int streamIndex, long packetIndex, Memory<byte> destination,
            CancellationToken cancellationToken = default) =>
            ReadPacketRangeAtAsync(streamIndex, packetIndex, 0, destination, cancellationToken);

        public async ValueTask<int> ReadPacketRangeAtAsync(int streamIndex, long packetIndex, int offset, Memory<byte> destination,
            CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureReadable();
                cancellationToken.ThrowIfCancellationRequested();
                AviTrack track = Track(streamIndex);
                AviPacketEntry entry = track.Packets[packetIndex];
                ArgumentOutOfRangeException.ThrowIfNegative(offset);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, entry.Length);
                int size = Math.Min(destination.Length, entry.Length - offset);
                if (size != 0)
                {
                    if (!track.ChunkHeadersVerified && entry.SourceChunkIndex is null)
                    {
                        await ValidatePacketExtentAsync(entry, cancellationToken).ConfigureAwait(false);
                    }
                    await ReadPacketBytesAsync(track, entry, offset, destination[..size], cancellationToken).ConfigureAwait(false);
                }
                return size;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }
    }
}
