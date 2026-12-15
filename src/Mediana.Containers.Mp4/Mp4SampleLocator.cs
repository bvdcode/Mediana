// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mp4
{
    internal static class Mp4SampleLocator
    {
        public static (int Chunk, int Run, uint Remaining, long Offset) FindChunk(Mp4SampleTable table,
            int sample, CancellationToken cancellationToken)
        {
            long remaining = sample;
            for (int run = 0; run < table.ChunkRuns.Count; run++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long firstChunk = table.ChunkRuns.UInt32(run) - 1L;
                long nextChunk = run + 1 < table.ChunkRuns.Count
                    ? table.ChunkRuns.UInt32(run + 1) - 1L : table.ChunkCount;
                uint perChunk = table.ChunkRuns.UInt32(run, 4);
                long count = (nextChunk - firstChunk) * perChunk;
                if (remaining < count)
                {
                    int chunk = checked((int)(firstChunk + remaining / perChunk));
                    int inChunk = (int)(remaining % perChunk);
                    long offset = checked(table.ChunkOffset(chunk) +
                        table.SampleByteCount(sample - inChunk, inChunk, cancellationToken));
                    return (chunk, run, perChunk - (uint)inChunk, offset);
                }
                remaining -= count;
            }
            throw new InvalidDataException("The MP4 chunk mapping does not contain the requested sample.");
        }

        public static (int Run, uint Remaining, long DecodeTime) FindTiming(Mp4Table timing, int sample,
            CancellationToken cancellationToken)
        {
            long decodeTime = 0;
            long remaining = sample;
            for (int run = 0; run < timing.Count; run++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                uint count = timing.UInt32(run);
                uint duration = timing.UInt32(run, 4);
                if (remaining < count)
                {
                    return (run, count - (uint)remaining, checked(decodeTime + remaining * duration));
                }
                decodeTime = checked(decodeTime + (long)count * duration);
                remaining -= count;
            }
            throw new InvalidDataException("The MP4 timing runs do not contain the requested sample.");
        }

        public static (int Run, uint Remaining) FindComposition(Mp4Table composition, int sample,
            CancellationToken cancellationToken)
        {
            uint remaining = (uint)sample;
            for (int run = 0; run < composition.Count; run++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                uint count = composition.UInt32(run);
                if (remaining < count)
                {
                    return (run, count - remaining);
                }
                remaining -= count;
            }
            throw new InvalidDataException("The MP4 composition runs do not contain the requested sample.");
        }
    }
}
