// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Avi
{
    internal readonly struct AviPacketEntry(long offset, long time, long duration, int length, uint chunkId, bool keyFrame)
    {
        public long Offset { get; init; } = offset;
        public long Time { get; } = time;
        public long Duration { get; init; } = duration;
        public int Length { get; init; } = length;
        public uint ChunkId { get; } = chunkId;
        public int ChunkLength { get; } = length;
        private const byte Key = 1;
        private const byte Checked = 2;
        private readonly byte restart = keyFrame ? Key : (byte)0;
        public bool KeyFrame
        {
            get => (restart & Key) != 0;
            init => restart = value ? (byte)(restart | Key) : (byte)(restart & ~Key);
        }
        public bool RestartChecked
        {
            get => (restart & Checked) != 0;
            init => restart = value ? (byte)(restart | Checked) : (byte)(restart & ~Checked);
        }
        private readonly bool indexedAudio;
        private readonly bool hasPresentationTime;
        private readonly bool hasPresentationDuration;
        private readonly long source = offset;
        private readonly long presentationTime;
        private readonly long presentationDuration;

        // Packed pictures keep the original chunk extent. Audio frames can span chunks
        // and address their first chunk through the track's physical index instead.
        public long ChunkDataOffset => !indexedAudio ? source : throw new InvalidOperationException("Audio frame requires its chunk index.");
        public long? SourceChunkIndex => indexedAudio ? source : null;

        public AviPacketEntry(long offset, long time, long duration, int length, uint chunkId, bool keyFrame, long sourceChunkIndex)
            : this(offset, time, duration, length, chunkId, keyFrame)
        {
            source = sourceChunkIndex;
            indexedAudio = true;
        }

        public long? PresentationTime
        {
            get => hasPresentationTime ? presentationTime : null;
            init
            {
                hasPresentationTime = value.HasValue;
                presentationTime = value.GetValueOrDefault();
            }
        }

        public long? PresentationDuration
        {
            get => hasPresentationDuration ? presentationDuration : null;
            init
            {
                hasPresentationDuration = value.HasValue;
                presentationDuration = value.GetValueOrDefault();
            }
        }
    }
}
