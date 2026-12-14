// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal static class MatroskaPacketIndexBuilder
    {
        public static async ValueTask<MatroskaPacketIndex> ReadAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, EbmlElement segment, IReadOnlyList<MatroskaTrack> tracks,
            MatroskaIndexOptions options, MatroskaMetadataLimits metadataLimits, int maximumSizeWidth = 8,
            CancellationToken token = default, bool documentEndVerified = false, MatroskaCodecConfiguration[]? configurations = null)
        {
            options.Validate();
            if (segment.Id != 0x18538067)
            {
                throw new ArgumentException("A Matroska Segment is required.", nameof(segment));
            }
            token.ThrowIfCancellationRequested();
            MatroskaElementBudget elementBudget = new(metadataLimits.MaximumElements);
            using MatroskaSegmentReader segments = new(source, allocator, maximumSizeWidth, elementBudget);
            MatroskaPacketIndex index = new(allocator, tracks, options);
            bool success = false;
            try
            {
                MatroskaAudioTimingBuilder?[]? audio = configurations is null ? null : index.CreateAudioBuilders(configurations, token);
                int prefixBytes = 0;
                if (audio is not null)
                {
                    foreach (MatroskaAudioTimingBuilder? builder in audio)
                    {
                        prefixBytes = Math.Max(prefixBytes, builder?.PrefixBytes ?? 0);
                    }
                }
                using MatroskaBlockReader blocks = new(source, allocator, options, prefixBytes);
                using MatroskaMetadataReader metadata = new(source, allocator, metadataLimits, maximumSizeWidth,
                    elementBudget, blocks.HeaderWindowBytes);
                long offset = segment.DataOffset;
                while (await segments.ReadChildAsync(segment, offset, token).ConfigureAwait(false) is EbmlElement child)
                {
                    if (child.Id == 0x1F43B675)
                    {
                        await ReadClusterAsync(metadata, blocks, index, audio, child, options.VerifyClusterChecksums, token).ConfigureAwait(false);
                    }
                    offset = child.EndOffset!.Value;
                }
                if (!documentEndVerified)
                {
                    await segments.VerifyDocumentEndAsync(segment, token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                if (audio is not null)
                {
                    for (int stream = 0; stream < audio.Length; stream++)
                    {
                        if (audio[stream] is MatroskaAudioTimingBuilder builder)
                        {
                            index.AudioTiming!.SetMetadata(stream, builder.Complete());
                            configurations![stream] = builder.Configuration;
                        }
                    }
                }
                index.Complete();
                success = true;
                return index;
            }
            finally
            {
                if (!success)
                {
                    index.Dispose();
                }
            }
        }

        private static async ValueTask ReadClusterAsync(MatroskaMetadataReader metadata, MatroskaBlockReader blocks,
            MatroskaPacketIndex index, MatroskaAudioTimingBuilder?[]? audio, EbmlElement cluster,
            bool verifyChecksum, CancellationToken token)
        {
            ulong? timestamp = null;
            long offset = cluster.DataOffset;
            while (await metadata.ReadChildAsync(cluster, offset, token, verifyChecksum).ConfigureAwait(false) is EbmlElement child)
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
                        await AddBlockAsync(new(child, header, false, default)).ConfigureAwait(false);
                        break;
                    case 0xA0:
                        MatroskaBlockGroup group = await MatroskaBlockGroupReader.ReadAsync(metadata, blocks, child, token).ConfigureAwait(false);
                        await AddBlockAsync(group).ConfigureAwait(false);
                        break;
                }
                offset = child.EndOffset!.Value;
            }
            if (timestamp is not ulong required)
            {
                throw new InvalidDataException("A Matroska Cluster requires a Timestamp.");
            }
            index.AddCluster(required);

            ValueTask AddBlockAsync(MatroskaBlockGroup group)
            {
                int stream = index.AddBlock(group.Block, group.Header, blocks, group.HasReferences, group.Extensions);
                return audio?[stream] is MatroskaAudioTimingBuilder builder
                    ? builder.AddBlockAsync(blocks, group.Header.FrameCount, group.Extensions.DiscardPaddingNanoseconds, token)
                    : ValueTask.CompletedTask;
            }
        }
    }
}
