// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core.Memory;

namespace Mediana.Execution
{
    /// <summary>Connects codec restart inspection to indexed packet ranges without changing the container cursor.</summary>
    public static class IndexedRandomAccessInspection
    {
        public static async ValueTask<RandomAccessInspection> InspectAsync(IIndexedContainerReader reader, int streamIndex,
            long packetIndex, IRandomAccessInspector inspector, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentNullException.ThrowIfNull(inspector);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegative(packetIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(packetIndex, reader.GetPacketCount(streamIndex));
            cancellationToken.ThrowIfCancellationRequested();
            if (reader is not IIndexedPacketRangeReader ranges || inspector is not IRangedRandomAccessInspector ranged)
            {
                return RandomAccessInspection.Inconclusive;
            }
            if (await ranges.GetPacketSizeAsync(streamIndex, packetIndex, cancellationToken).ConfigureAwait(false) is not int size)
            {
                return RandomAccessInspection.Inconclusive;
            }
            return await ranged.InspectAsync(size, ReadExactlyAsync, allocator, cancellationToken).ConfigureAwait(false);

            async ValueTask ReadExactlyAsync(int offset, Memory<byte> destination, CancellationToken token)
            {
                int read = await ranges.ReadPacketRangeAtAsync(streamIndex, packetIndex, offset, destination, token).ConfigureAwait(false);
                if (read != destination.Length)
                {
                    throw new InvalidDataException("The indexed packet changed during random access inspection.");
                }
            }
        }
    }
}
