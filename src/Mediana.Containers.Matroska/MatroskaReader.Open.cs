// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    public partial class MatroskaReader
    {
        public static async ValueTask<MatroskaReader> OpenAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, MatroskaReadOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            MatroskaDocument document = await ReadSegmentAsync(source, allocator, options, null, cancellationToken).ConfigureAwait(false);
            return CreateIndexed(source, allocator, options, document, document.Index!, document.Configurations, cancellationToken);
        }

        public static async ValueTask<IContainerSeekIndex> OpenSeekIndexAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, MatroskaReadOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            MatroskaClusterDirectory directory = new(allocator, options.MaxIndexBytes);
            bool success = false;
            try
            {
                MatroskaDocument document = await ReadSegmentAsync(source, allocator, options, directory, cancellationToken).ConfigureAwait(false);
                MatroskaSeekIndex index = new(source, allocator, options, document, directory);
                success = true;
                return index;
            }
            finally
            {
                if (!success) { directory.Dispose(); }
            }
        }

        internal static MatroskaReader CreateIndexed(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            MatroskaReadOptions options, MatroskaDocument document, MatroskaPacketIndex index,
            MatroskaCodecConfiguration[] configurations, CancellationToken cancellationToken)
        {
            MatroskaHeader header = document.Header;
            MatroskaSegmentMetadata metadata = document.Metadata;
            IReadOnlyList<MatroskaTrack> tracks = document.Tracks;
            IReadOnlyList<MatroskaAttachmentInfo> attachments = document.Attachments;
            MatroskaSegmentInfo info = metadata.Info;
            MatroskaPacketSource? packets = null;
            bool success = false;
            try
            {
                IReadOnlyList<MatroskaTrackInfo> descriptions = Array.AsReadOnly(tracks.Select((track, stream) =>
                    new MatroskaTrackInfo(track, configurations[stream].Stream)).ToArray());
                ContainerInfo commonInfo = CreateInfo(metadata, tracks, index, header.DocumentType);
                packets = new(source, allocator, index, tracks, configurations, info.TimestampScale,
                    options.IndexOptions, options.MetadataLimits, header.MaximumSizeWidth, header.DocumentType);
                packets.InitializePresentation(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                MatroskaAttachmentSource attachmentSource = new(source, allocator, attachments, options.MaxAttachmentBytes);
                MatroskaReader reader = new(index, packets, info, descriptions, commonInfo, attachmentSource);
                success = true;
                return reader;
            }
            finally
            {
                if (!success)
                {
                    packets?.Dispose();
                    index.Dispose();
                }
            }
        }

        private static ValueTask<MatroskaDocument> ReadSegmentAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, MatroskaReadOptions options, MatroskaClusterDirectory? directory,
            CancellationToken token, bool cuesOnly = false) =>
            MatroskaDocumentReader.ReadAsync(source, allocator, options, directory, token, cuesOnly);

    }
}
