// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mp4
{
    internal class Mp4LinearPcmIndex : IMp4SampleIndex
    {
        private const int FramesPerPacket = 1024;
        private readonly Mp4SampleTable table;
        private readonly (int FirstChunk, int FirstPacket, int FirstFrame, int FramesPerChunk, int PacketsPerChunk)[] runs;

        public Mp4LinearPcmIndex(Mp4SampleTable table, int maximumPackets, CancellationToken cancellationToken)
        {
            this.table = table;
            Mp4Table chunks = table.ChunkRuns;
            runs = new (int, int, int, int, int)[chunks.Count];
            int packets = 0;
            int frames = 0;
            for (int run = 0; run < runs.Length; run++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int chunk = (int)chunks.UInt32(run) - 1;
                int end = run + 1 == runs.Length ? table.ChunkCount : (int)chunks.UInt32(run + 1) - 1;
                int framesPerChunk = (int)chunks.UInt32(run, 4);
                int packetsPerChunk = 1 + (framesPerChunk - 1) / FramesPerPacket;
                runs[run] = (chunk, packets, frames, framesPerChunk, packetsPerChunk);
                packets += (end - chunk) * packetsPerChunk;
                if (packets > maximumPackets)
                {
                    throw new NotSupportedException("The MP4 sample count exceeds the configured limit.");
                }
                frames += (end - chunk) * framesPerChunk;
            }
            SampleCount = packets;
        }

        public int SampleCount { get; }
        public long PayloadBytes => table.PayloadBytes;
        public long DecodeDurationTicks => table.DecodeDurationTicks;
        public long DecodeTimeLeadTicks => 0;
        public bool RequiresPresentationTiming => false;

        public IMp4SampleCursor CreateCursor() => new Mp4LinearPcmCursor(this);

        public Mp4SampleLocation Locate(int sample, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentOutOfRangeException.ThrowIfNegative(sample);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sample, SampleCount);
            return Locate(sample);
        }

        internal Mp4SampleLocation Locate(int packet)
        {
            int low = 0;
            int high = runs.Length;
            while (high - low > 1)
            {
                int middle = low + (high - low) / 2;
                if (runs[middle].FirstPacket <= packet)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            (int firstChunk, int firstPacket, int firstFrame, int framesPerChunk, int packetsPerChunk) = runs[low];
            int chunk = (packet - firstPacket) / packetsPerChunk;
            int frameInChunk = (packet - firstPacket) % packetsPerChunk * FramesPerPacket;
            int count = Math.Min(FramesPerPacket, framesPerChunk - frameInChunk);
            long timestamp = firstFrame + chunk * framesPerChunk + frameInChunk;
            long offset = table.ChunkOffset(firstChunk + chunk) + (long)frameInChunk * table.PcmFrameBytes;
            return new(offset, count * table.PcmFrameBytes, timestamp, timestamp, (uint)count, IsSync: true);
        }

        public int? FindSeekSample(Int128 target, int beforeSample, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (beforeSample == 0)
            {
                return null;
            }
            int low = 0;
            int high = beforeSample;
            while (high - low > 1)
            {
                int middle = low + (high - low) / 2;
                if (Locate(middle).PresentationTime <= target)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            return low;
        }

        public int FindSyncSample(int sample) => sample;

        public long GetPresentationEnd(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return DecodeDurationTicks;
        }
    }
}
