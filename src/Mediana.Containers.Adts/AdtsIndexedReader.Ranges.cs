// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Containers.Adts
{
    public partial class AdtsIndexedReader
    {
        public ValueTask<int?> GetPacketSizeAsync(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                int index = RequirePacket(streamIndex, packetIndex);
                cancellationToken.ThrowIfCancellationRequested();
                return ValueTask.FromResult<int?>(locations[index].ByteLength);
            }
            finally
            {
                Exit();
            }
        }

        public ValueTask<int> ReadPacketPrefixAtAsync(int streamIndex, long packetIndex, Memory<byte> destination,
            CancellationToken cancellationToken = default) =>
            ReadPacketRangeAtAsync(streamIndex, packetIndex, 0, destination, cancellationToken);

        public async ValueTask<int> ReadPacketRangeAtAsync(int streamIndex, long packetIndex, int offset,
            Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                AdtsFrameLocation location = locations[RequirePacket(streamIndex, packetIndex)];
                cancellationToken.ThrowIfCancellationRequested();
                ArgumentOutOfRangeException.ThrowIfNegative(offset);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, location.ByteLength);
                int count = Math.Min(destination.Length, location.ByteLength - offset);
                if (count != 0)
                {
                    await source.ReadRequiredAtAsync(location.Offset + offset, destination[..count], cancellationToken)
                        .ConfigureAwait(false);
                }
                return count;
            }
            finally
            {
                Exit();
            }
        }
    }
}
