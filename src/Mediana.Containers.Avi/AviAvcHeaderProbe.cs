// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Avi
{
    internal class AviAvcHeaderProbe(IRandomAccessByteSource source, MediaBufferAllocator allocator, bool coalesceHeaders)
        : AvcHeaderProbe(source.ReadExactlyAtAsync, allocator)
    {
        private static int PrefixLength(in AviPacketEntry entry) =>
            Math.Min(entry.Length, entry.KeyFrame ? HeaderBytes : InitialSliceBytes);

        public async ValueTask PrepareChunkAsync(AviPacketIndex packets, long packetIndex,
            AviPacketEntry entry, CancellationToken token)
        {
            long start = entry.Offset - AviChunk.HeaderBytes;
            int prefixLength = AviChunk.HeaderBytes + PrefixLength(entry);
            if (!Contains(start, prefixLength))
            {
                int length = coalesceHeaders
                    ? PacketReadWindow.Measure(packets, packetIndex, start, prefixLength, ReadAheadBytes,
                        static next => checked(next.Offset + PrefixLength(next)), token)
                    : prefixLength;
                await ReadWindowAsync(start, length, token).ConfigureAwait(false);
            }
            ReadOnlySpan<byte> chunk = WindowAt(start);
            if (BinaryPrimitives.ReadUInt32LittleEndian(chunk) != entry.ChunkId ||
                BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]) != entry.Length)
            {
                throw new InvalidDataException("The AVI AVC index disagrees with its data chunk.");
            }
        }
    }
}
