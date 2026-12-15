// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Avi
{
    internal class AviAvcHeaderProbe(IRandomAccessByteSource source, MediaBufferAllocator allocator)
        : AvcHeaderProbe(source.ReadExactlyAtAsync, allocator)
    {
        private const int ChunkHeaderBytes = 8;

        public async ValueTask<H264SliceHeader> ReadAsync(AviPacketIndex packets, long packetIndex,
            AvcParameterSets parameters, CancellationToken token)
        {
            AviPacketEntry entry = packets[packetIndex];
            long start = entry.Offset - ChunkHeaderBytes;
            int prefixLength = ChunkHeaderBytes + Math.Min(entry.Length, HeaderBytes);
            if (!Contains(start, prefixLength))
            {
                await ReadPacketWindowAsync(packets, packetIndex, start, prefixLength, token).ConfigureAwait(false);
            }
            ReadOnlySpan<byte> chunk = WindowAt(start);
            if (BinaryPrimitives.ReadUInt32LittleEndian(chunk) != entry.ChunkId ||
                BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]) != entry.Length)
            {
                throw new InvalidDataException("The AVI AVC index disagrees with its data chunk.");
            }
            return await ReadAsync(entry.Offset, entry.Length, packetIndex == 0, parameters, token).ConfigureAwait(false);
        }

        private async ValueTask ReadPacketWindowAsync(AviPacketIndex packets, long index, long start,
            int prefixLength, CancellationToken token)
        {
            long length = prefixLength;
            for (long next = index + 1; next < packets.Count; next++)
            {
                token.ThrowIfCancellationRequested();
                AviPacketEntry entry = packets[next];
                long distance = entry.Offset - start;
                int prefix = Math.Min(entry.Length, HeaderBytes);
                if (distance > ReadAheadBytes - prefix)
                {
                    break;
                }
                // Coalesce nearby headers only while the entire span fits a single small read.
                length = distance + prefix;
            }
            await ReadWindowAsync(start, (int)length, token).ConfigureAwait(false);
        }
    }
}
