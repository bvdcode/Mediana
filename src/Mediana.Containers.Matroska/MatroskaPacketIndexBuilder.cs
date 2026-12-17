// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    /// <summary>Builds packet and presentation metadata as clusters arrive. Complete transfers ownership of the index.</summary>
    internal class MatroskaPacketIndexBuilder : IDisposable
    {
        private readonly MatroskaPacketIndex index;
        private readonly MatroskaCodecConfiguration[]? configurations;
        private readonly MatroskaAudioTimingBuilder?[]? audio;
        private readonly MatroskaVideoVisibility visibility;
        private readonly MatroskaBlockReader blocks;
        private readonly MatroskaMetadataReader metadata;
        private readonly long? inputLength;
        private readonly bool verifyChecksum;
        private readonly ulong? selectedTrack;
        private bool transferred;

        public MatroskaPacketIndexBuilder(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            IReadOnlyList<MatroskaTrack> tracks, MatroskaIndexOptions options, MatroskaMetadataLimits metadataLimits,
            int maximumSizeWidth, MatroskaElementBudget elementBudget, MatroskaCodecConfiguration[]? configurations, CancellationToken token,
            int? videoStream = null)
        {
            this.configurations = configurations;
            selectedTrack = videoStream.HasValue ? tracks[videoStream.Value].Number : null;
            inputLength = source.Length;
            verifyChecksum = options.VerifyClusterChecksums;
            visibility = new(source, allocator);
            index = new(allocator, tracks, options);
            bool created = false;
            try
            {
                int prefixBytes = 0;
                if (configurations is not null && videoStream is int selected)
                {
                    prefixBytes = MatroskaVideoVisibility.PrefixBytes(configurations[selected].Stream.CodecId);
                }
                else if (configurations is not null)
                {
                    audio = index.CreateAudioBuilders(configurations, token);
                    for (int stream = 0; stream < configurations.Length; stream++)
                    {
                        prefixBytes = Math.Max(prefixBytes, audio[stream]?.PrefixBytes ??
                            MatroskaVideoVisibility.PrefixBytes(configurations[stream].Stream.CodecId));
                    }
                }
                blocks = new(source, allocator, options, prefixBytes);
                metadata = new(source, allocator, metadataLimits, maximumSizeWidth, elementBudget, blocks.HeaderWindowBytes);
                created = true;
            }
            finally
            {
                if (!created)
                {
                    blocks?.Dispose();
                    index.Dispose();
                    visibility.Dispose();
                }
            }
        }

        public static async ValueTask<MatroskaPacketIndex> ReadAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, EbmlElement segment, IReadOnlyList<MatroskaTrack> tracks,
            MatroskaIndexOptions options, MatroskaMetadataLimits metadataLimits, int maximumSizeWidth = 8,
            CancellationToken token = default, MatroskaCodecConfiguration[]? configurations = null)
        {
            options.Validate();
            if (segment.Id != 0x18538067)
            {
                throw new ArgumentException("A Matroska Segment is required.", nameof(segment));
            }
            token.ThrowIfCancellationRequested();
            MatroskaElementBudget elementBudget = new(metadataLimits.MaximumElements);
            using MatroskaSegmentReader segments = new(source, allocator, maximumSizeWidth, elementBudget);
            using MatroskaPacketIndexBuilder builder = new(source, allocator, tracks, options, metadataLimits,
                maximumSizeWidth, elementBudget, configurations, token);
            await builder.ReadClustersAsync(segments, segment, segment.DataOffset, token).ConfigureAwait(false);
            await segments.VerifyDocumentEndAsync(segment, token).ConfigureAwait(false);
            return builder.Complete(token);
        }

        public async ValueTask ReadClustersAsync(MatroskaSegmentReader segments, EbmlElement segment, long offset, CancellationToken token)
        {
            while (await segments.ReadChildAsync(segment, offset, token, verifyChecksum).ConfigureAwait(false) is EbmlElement child)
            {
                offset = child.Id == 0x1F43B675
                    ? await ReadClusterAsync(child, segment, token).ConfigureAwait(false)
                    : child.EndOffset!.Value;
            }
        }

        public MatroskaPacketIndex Complete(CancellationToken token, bool partialWindow = false)
        {
            token.ThrowIfCancellationRequested();
            if (audio is not null)
            {
                for (int stream = 0; stream < audio.Length; stream++)
                {
                    if (audio[stream] is MatroskaAudioTimingBuilder builder)
                    {
                        if (partialWindow && !builder.HasFrames) { continue; }
                        index.AudioTiming!.SetMetadata(stream, builder.Complete());
                        configurations![stream] = builder.Configuration;
                    }
                }
            }
            index.Complete();
            transferred = true;
            return index;
        }

        public async ValueTask<long> ReadClusterAsync(EbmlElement cluster, EbmlElement segment, CancellationToken token)
        {
            bool unknownSize = cluster.EndOffset is null;
            if (unknownSize)
            {
                cluster = cluster with { EndOffset = segment.EndOffset ?? inputLength };
            }
            ulong? timestamp = null;
            long offset = cluster.DataOffset;
            while (await metadata.ReadChildAsync(cluster, offset, token, verifyChecksum, unknownSize).ConfigureAwait(false) is EbmlElement child)
            {
                switch (child.Id)
                {
                    case 0xE7:
                        if (timestamp is not null)
                        {
                            throw new InvalidDataException("A Matroska Cluster has duplicate timestamps.");
                        }
                        timestamp = await metadata.ReadUnsignedAsync(child, 0, token).ConfigureAwait(false);
                        break;
                    case 0xA3:
                        MatroskaBlockHeader header = await blocks.ReadAsync(child, token, metadata.GetDataPrefix(child)).ConfigureAwait(false);
                        await AddBlockAsync(new(child, header, false, default), token).ConfigureAwait(false);
                        break;
                    case 0xA0:
                        MatroskaBlockGroup group = await MatroskaBlockGroupReader.ReadAsync(metadata, blocks, child, token).ConfigureAwait(false);
                        await AddBlockAsync(group, token).ConfigureAwait(false);
                        break;
                }
                offset = child.EndOffset!.Value;
            }
            if (timestamp is not ulong required)
            {
                throw new InvalidDataException("A Matroska Cluster requires a Timestamp.");
            }
            index.AddCluster(required);
            return offset;
        }

        private ValueTask AddBlockAsync(MatroskaBlockGroup group, CancellationToken token)
        {
            if (selectedTrack is ulong number && group.Header.TrackNumber != number)
            {
                return ValueTask.CompletedTask;
            }
            int stream = index.AddBlock(group.Block, group.Header, blocks, group.HasReferences, group.Extensions);
            if (audio?[stream] is MatroskaAudioTimingBuilder builder)
            {
                return builder.AddBlockAsync(blocks, group.Header.FrameCount, group.Extensions.DiscardPaddingNanoseconds, token);
            }
            if (configurations?[stream].Stream is { Kind: MediaKind.Video } video &&
                (group.Header.IsInvisible || MatroskaVideoVisibility.PrefixBytes(video.CodecId) != 0))
            {
                return IndexDisplayFlagsAsync(stream, group.Header, video.CodecId, token);
            }
            return ValueTask.CompletedTask;
        }

        private async ValueTask IndexDisplayFlagsAsync(int stream, MatroskaBlockHeader header, string codec, CancellationToken token)
        {
            for (int frame = 0; frame < header.FrameCount; frame++)
            {
                if (!await visibility.IsVisibleAsync(blocks, frame, codec, header.IsInvisible, token).ConfigureAwait(false))
                {
                    index.MarkHidden(stream, header.FrameCount, frame);
                }
            }
        }

        public void Dispose()
        {
            metadata.Dispose();
            blocks.Dispose();
            visibility.Dispose();
            if (!transferred)
            {
                index.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}
