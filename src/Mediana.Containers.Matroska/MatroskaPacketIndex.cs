// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Containers.Matroska
{
    /// <summary>Native block index in source order with independent per-track packet lookup.
    /// Owns allocator-backed pages. Read access begins after completion; disposal must not overlap reads.</summary>
    internal class MatroskaPacketIndex : IDisposable
    {
        private readonly MatroskaIndexTable<MatroskaIndexedBlock> blocks;
        private readonly MatroskaIndexTable<ulong> clusters;
        private readonly MatroskaIndexTable<long> laceBoundaries;
        private readonly MatroskaIndexTable<MatroskaBlockExtensions> extensions;
        private readonly MatroskaTrackIndex[] tracks;
        private readonly Dictionary<ulong, int> trackNumbers;
        private readonly MatroskaIndexOptions options;
        private readonly MatroskaIndexBudget budget;
        private int missingBlockDurations;
        private int misplacedKeyFrameFlags;
        private int recoveredAlphaAdditionLimits;
        private bool complete;
        private bool disposed;

        public MatroskaPacketIndex(MediaBufferAllocator allocator, IReadOnlyList<MatroskaTrack> tracks, MatroskaIndexOptions options)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentNullException.ThrowIfNull(tracks);
            options.Validate();
            this.options = options;
            budget = new(allocator, options.MaximumIndexBytes);
            blocks = new(budget);
            clusters = new(budget);
            laceBoundaries = new(budget);
            extensions = new(budget);
            this.tracks = new MatroskaTrackIndex[tracks.Count];
            trackNumbers = new(tracks.Count);
            for (int index = 0; index < tracks.Count; index++)
            {
                MatroskaTrack track = tracks[index];
                ArgumentNullException.ThrowIfNull(track);
                if (track.Number == 0 || !trackNumbers.TryAdd(track.Number, index))
                {
                    throw new ArgumentException("The native Matroska tracks require distinct positive numbers.", nameof(tracks));
                }
                this.tracks[index] = new(track, budget);
            }
        }

        public int BlockCount { get { EnsureReadable(); return blocks.Count; } }
        public int ClusterCount { get { EnsureReadable(); return clusters.Count; } }
        public int TrackCount { get { EnsureReadable(); return tracks.Length; } }

        internal MatroskaAudioTimingIndex? AudioTiming { get; private set; }

        internal MatroskaAudioTimingBuilder?[] CreateAudioBuilders(IReadOnlyList<MatroskaCodecConfiguration> configurations,
            CancellationToken token)
        {
            EnsureBuilding();
            if (configurations.Count != tracks.Length)
            {
                throw new ArgumentException("The Matroska codec configurations must match the declared tracks.", nameof(configurations));
            }
            MatroskaAudioTimingBuilder?[] builders = new MatroskaAudioTimingBuilder?[tracks.Length];
            for (int stream = 0; stream < tracks.Length; stream++)
            {
                token.ThrowIfCancellationRequested();
                if (MatroskaAudioTimingBuilder.RequiresTiming(configurations[stream]))
                {
                    AudioTiming ??= new(tracks.Length);
                    builders[stream] = new(configurations[stream], tracks[stream].Track, AudioTiming.AddStream(stream, budget), token);
                }
            }
            return builders;
        }

        internal WritableMediaBuffer AllocatePacketMetadataStorage(int length)
        {
            EnsureReadable();
            return budget.Allocate(length);
        }

        internal void AddCluster(ulong timestamp)
        {
            EnsureBuilding();
            clusters.Add(timestamp);
        }

        internal int AddBlock(EbmlElement block, MatroskaBlockHeader header, MatroskaBlockReader frames,
            bool hasReferences, MatroskaBlockExtensions extra)
        {
            EnsureBuilding();
            if (blocks.Count == options.MaximumBlocks)
            {
                throw new NotSupportedException("Matroska exceeds the configured block count.");
            }
            if (!trackNumbers.TryGetValue(header.TrackNumber, out int streamIndex))
            {
                throw new InvalidDataException("A Matroska block references an undeclared track number.");
            }
            MatroskaTrackIndex track = tracks[streamIndex];
            if (header.FrameCount > options.MaximumPacketsPerTrack - track.PacketCount)
            {
                throw new NotSupportedException("Matroska exceeds the configured per-track packet count.");
            }
            if (!track.Track.Flags.Lacing && header.Lacing != MatroskaLacingMode.None)
            {
                throw new InvalidDataException("A Matroska block uses lacing forbidden by its track.");
            }
            if (!header.IsSimpleBlock && (header.Flags & 0x80) != 0)
            {
                misplacedKeyFrameFlags++;
            }
            if (!header.IsSimpleBlock && track.Track.Timing.DefaultDurationNanoseconds is not null && extra.DurationTicks is null)
            {
                if (!options.ValidationMode.AllowsRecovery())
                {
                    throw new InvalidDataException("A Matroska BlockGroup with a track DefaultDuration requires BlockDuration.");
                }
                missingBlockDurations++;
            }
            if (extra.BlockAdditions is not null && track.BlockAdditionLimit == 0 &&
                track.Track.Video?.AlphaMode == 1 && options.ValidationMode.AllowsRecovery())
            {
                track.BlockAdditionLimit = 1;
                recoveredAlphaAdditionLimits++;
            }
            long end = block.EndOffset ?? throw new InvalidDataException("An indexed Matroska block requires a known extent.");
            long payloadBytes = end - header.PayloadOffset;
            if (payloadBytes < 0)
            {
                throw new InvalidDataException("The Matroska block payload exceeds its extent.");
            }
            int extensionIndex = -1;
            if (extra.HasValues)
            {
                extensionIndex = extensions.Count;
                extensions.Add(extra);
            }
            int firstBoundary = -1;
            if (header.Lacing is MatroskaLacingMode.Xiph or MatroskaLacingMode.Ebml)
            {
                // The block supplies both outer boundaries. A lace can span more than 2 GiB.
                firstBoundary = laceBoundaries.Count;
                for (int frame = 1; frame < header.FrameCount; frame++)
                {
                    laceBoundaries.Add(frames.GetFrame(frame).Offset);
                }
            }

            track.Blocks.Add(new(track.PacketCount, blocks.Count));
            blocks.Add(new(header.PayloadOffset, end, clusters.Count, streamIndex, extensionIndex, firstBoundary,
                header.RelativeTimestamp, checked((ushort)header.FrameCount), header.Flags, header.IsSimpleBlock, hasReferences));
            track.PacketCount = checked(track.PacketCount + header.FrameCount);
            track.PayloadBytes = checked(track.PayloadBytes + payloadBytes);
            return streamIndex;
        }

        internal void Complete()
        {
            EnsureBuilding();
            if (missingBlockDurations != 0)
            {
                options.WarningHandler?.Invoke($"Accepted {missingBlockDurations} Matroska BlockGroup entries without BlockDuration on tracks that declare DefaultDuration.");
            }
            if (misplacedKeyFrameFlags != 0)
            {
                options.WarningHandler?.Invoke($"Ignored a SimpleBlock key-frame flag on {misplacedKeyFrameFlags} Matroska BlockGroup blocks. BlockGroup references determine whether the packets can be used for seeking.");
            }
            if (recoveredAlphaAdditionLimits != 0)
            {
                options.WarningHandler?.Invoke($"Accepted Matroska BlockAddID 1 for alpha tracks without a positive MaxBlockAdditionID ({recoveredAlphaAdditionLimits} affected).");
            }
            complete = true;
        }

        public MatroskaIndexedBlock GetBlock(int index)
        {
            EnsureReadable();
            return blocks.Get(index);
        }

        public MatroskaFrameRange GetFrame(MatroskaPacketAddress address) =>
            GetFrame(GetBlock(address.BlockIndex), address.FrameIndex);

        public MatroskaFrameRange GetFrame(MatroskaIndexedBlock block, int frameIndex)
        {
            EnsureReadable();
            ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frameIndex, block.FrameCount);
            if (block.FirstBoundary < 0)
            {
                long length = block.EndOffset - block.PayloadOffset;
                if (block.FrameCount == 1)
                {
                    return new(block.PayloadOffset, checked((int)length));
                }
                long frameBytes = length / block.FrameCount;
                return new(block.PayloadOffset + frameIndex * frameBytes, checked((int)frameBytes));
            }

            int boundary = block.FirstBoundary + frameIndex;
            long start = frameIndex == 0 ? block.PayloadOffset : laceBoundaries.Get(boundary - 1);
            long end = frameIndex == block.FrameCount - 1 ? block.EndOffset : laceBoundaries.Get(boundary);
            return new(start, checked((int)(end - start)));
        }

        public ulong GetClusterTimestamp(int index)
        {
            EnsureReadable();
            return clusters.Get(index);
        }

        public MatroskaBlockExtensions? GetExtensions(MatroskaIndexedBlock block)
        {
            EnsureReadable();
            if (block.ExtensionsIndex < 0)
            {
                return null;
            }
            return extensions.Get(block.ExtensionsIndex);
        }

        internal void MarkHidden(int stream, int frameCount, int frameIndex)
        {
            MatroskaTrackIndex track = tracks[stream];
            track.HiddenPackets.Add(track.PacketCount - frameCount + frameIndex);
        }

        public MatroskaIndexTable<long> GetHiddenPackets(int stream) => GetTrack(stream).HiddenPackets;

        public long GetPacketCount(int streamIndex) => GetTrack(streamIndex).PacketCount;
        public long GetPayloadBytes(int streamIndex) => GetTrack(streamIndex).PayloadBytes;
        public ulong GetBlockAdditionLimit(int streamIndex) => GetTrack(streamIndex).BlockAdditionLimit;

        public MatroskaPacketAddress Locate(int streamIndex, long packetIndex)
        {
            MatroskaTrackIndex track = GetTrack(streamIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(packetIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(packetIndex, track.PacketCount);
            if (track.PacketCount == track.Blocks.Count)
            {
                return new(track.Blocks.Get((int)packetIndex).BlockIndex, 0);
            }
            int low = 0;
            int high = track.Blocks.Count;
            while (low + 1 < high)
            {
                int middle = low + (high - low) / 2;
                if (track.Blocks.Get(middle).FirstPacketIndex <= packetIndex)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            MatroskaTrackBlock location = track.Blocks.Get(low);
            return new(location.BlockIndex, checked((int)(packetIndex - location.FirstPacketIndex)));
        }

        internal long GetPacketIndex(MatroskaPacketAddress address)
        {
            MatroskaIndexedBlock block = GetBlock(address.BlockIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(address.FrameIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(address.FrameIndex, block.FrameCount);
            MatroskaTrackIndex track = tracks[block.StreamIndex];
            int low = 0, high = track.Blocks.Count;
            while (low + 1 < high)
            {
                int middle = low + (high - low) / 2;
                if (track.Blocks.Get(middle).BlockIndex <= address.BlockIndex) { low = middle; }
                else { high = middle; }
            }
            return checked(track.Blocks.Get(low).FirstPacketIndex + address.FrameIndex);
        }

        private MatroskaTrackIndex GetTrack(int streamIndex)
        {
            EnsureReadable();
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(streamIndex, tracks.Length);
            return tracks[streamIndex];
        }

        private void EnsureReadable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!complete)
            {
                throw new InvalidOperationException("The Matroska packet index is incomplete.");
            }
        }

        private void EnsureBuilding()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (complete)
            {
                throw new InvalidOperationException("The Matroska packet index is already complete.");
            }
        }

        public void Dispose()
        {
            disposed = true;
            AudioTiming?.Dispose();
            blocks.Dispose();
            clusters.Dispose();
            laceBoundaries.Dispose();
            extensions.Dispose();
            foreach (MatroskaTrackIndex track in tracks)
            {
                track.Blocks.Dispose();
                track.HiddenPackets.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}
