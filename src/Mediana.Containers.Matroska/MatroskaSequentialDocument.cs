// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Metadata;

namespace Mediana.Containers.Matroska
{
    /// <summary>Opens the declarations preceding media and traverses clusters without seeking or waiting for a cluster's end.</summary>
    internal class MatroskaSequentialDocument : IDisposable
    {
        private readonly MatroskaSequentialInput input;
        private readonly MatroskaReadOptions options;
        private readonly EbmlElement segment;
        private readonly MatroskaMetadataByteBudget bytes;
        private EbmlElement? cluster;
        private ulong? timestamp;

        private MatroskaSequentialDocument(MatroskaSequentialInput input, MediaBufferAllocator allocator,
            MatroskaReadOptions options, EbmlElement segment, MatroskaHeader header, MatroskaElementBudget elements)
        {
            this.input = input;
            this.options = options;
            this.segment = segment;
            Header = header;
            bytes = new(options.MaxMetadataBytes);
            Metadata = new(input, allocator, options.MetadataLimits, header.MaximumSizeWidth, elements);
        }

        public MatroskaHeader Header { get; }
        public MatroskaMetadataReader Metadata { get; }
        public ulong Timestamp => timestamp ?? throw new InvalidDataException("A streaming Cluster requires Timestamp before its blocks.");
        private long? SegmentEnd => segment.EndOffset ?? input.Length;

        public static async ValueTask<MatroskaSequentialDocument> OpenAsync(MatroskaSequentialInput input,
            MediaBufferAllocator allocator, MatroskaReadOptions options, CancellationToken token)
        {
            EbmlElement? first = await input.PeekHeaderAsync(input.Length, token).ConfigureAwait(false);
            if (first is not { Id: 0x1A45DFA3, EndOffset: long body, DataSize: > 0 } header)
            {
                throw new InvalidDataException("A Matroska file must start with a bounded EBML document header.");
            }
            if (body > options.MaxHeaderBytes)
            {
                throw new NotSupportedException("The EBML document header exceeds the configured byte limit.");
            }
            await input.RequireAsync(body, token).ConfigureAwait(false);
            MatroskaHeader fields = MatroskaHeaderReader.Parse(input.Available.Span[(int)header.DataOffset..(int)body], body, token);
            input.Advance((int)body);
            input.MaximumSizeWidth = fields.MaximumSizeWidth;
            MatroskaElementBudget elements = new(options.MaxElements);
            while (await input.PeekHeaderAsync(input.Length, token).ConfigureAwait(false) is EbmlElement root)
            {
                elements.Reserve();
                input.Advance((int)(root.DataOffset - input.Position));
                if (root.Id == 0x18538067)
                {
                    return new(input, allocator, options, root, fields, elements);
                }
                if (root.Id != 0xEC || root.DataSize is not long size)
                {
                    throw new InvalidDataException("The Matroska EBML header must be followed by a Segment.");
                }
                await input.SkipAsync(size, token).ConfigureAwait(false);
            }
            throw new InvalidDataException("The Matroska Segment is missing.");
        }

        public async ValueTask<(MatroskaSegmentMetadata Info, IReadOnlyList<MatroskaTrack> Tracks,
            MatroskaCodecConfiguration[] Configurations)> ReadDeclarationsAsync(MediaBufferAllocator allocator, CancellationToken token)
        {
            MatroskaSegmentMetadata? info = null;
            IReadOnlyList<MatroskaTrack>? tracks = null;
            MatroskaCodecConfiguration[]? configurations = null;
            List<MediaTag> tags = [];
            while (await input.PeekHeaderAsync(SegmentEnd, token).ConfigureAwait(false) is EbmlElement child)
            {
                if (child.Id == 0x1F43B675)
                {
                    if (info is null || tracks is null)
                    {
                        throw new NotSupportedException("Sequential Matroska reading requires Info and Tracks before the first Cluster.");
                    }
                    break;
                }
                EnterSegmentChild(child);
                long size = RequireSize(child);
                if (child.Id is 0x1549A966 or 0x1654AE6B or 0x1254C367)
                {
                    bytes.Reserve(size);
                    await input.RequireAsync(size, token).ConfigureAwait(false);
                    switch (child.Id)
                    {
                        case 0x1549A966 when info is null:
                            info = await MatroskaInfoReader.ReadMetadataAsync(Metadata, child, token).ConfigureAwait(false);
                            break;
                        case 0x1654AE6B when tracks is null:
                            tracks = await MatroskaTracksReader.ReadAsync(Metadata, child, token).ConfigureAwait(false);
                            configurations = await MatroskaCodecReader.ReadDeclaredAsync(input, allocator, tracks,
                                options.MaxCodecConfigurationBytes, options.MaxTotalCodecConfigurationBytes, token).ConfigureAwait(false);
                            break;
                        case 0x1254C367:
                            await MatroskaTagsReader.ReadSegmentTagsAsync(Metadata, child, tags, token).ConfigureAwait(false);
                            break;
                        default:
                            throw RepeatedDeclaration();
                    }
                }
                await input.SkipAsync(size, token).ConfigureAwait(false);
            }
            if (info is null || tracks is null || configurations is null)
            {
                throw new InvalidDataException("Matroska Info and Tracks are required.");
            }
            if (tags.Count != 0)
            {
                info = info with { Tags = info.Tags.Concat(tags).ToArray() };
            }
            return (info, tracks, configurations);
        }

        public async ValueTask<EbmlElement?> NextBlockAsync(CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (cluster?.EndOffset == input.Position)
                {
                    EndCluster();
                }
                long? limit = cluster?.EndOffset ?? SegmentEnd;
                EbmlElement child;
                if (input.Position == limit || !input.TryPeekHeader(limit, out child))
                {
                    EbmlElement? next = await input.PeekHeaderAsync(limit, token).ConfigureAwait(false);
                    if (next is not EbmlElement element)
                    {
                        if (cluster.HasValue)
                        {
                            EndCluster();
                        }
                        return null;
                    }
                    child = element;
                }
                if (cluster is { EndOffset: null } && MatroskaSegmentReader.IsBoundary(child.Id))
                {
                    EndCluster();
                }
                if (cluster is not EbmlElement parent)
                {
                    EnterSegmentChild(child);
                    if (child.Id == 0x1F43B675)
                    {
                        cluster = child;
                        continue;
                    }
                    if (child.Id is 0x1549A966 or 0x1654AE6B)
                    {
                        throw RepeatedDeclaration();
                    }
                    await input.SkipAsync(RequireSize(child), token).ConfigureAwait(false);
                    continue;
                }
                Metadata.ReserveElement();
                ValidateChecksumPlacement(parent, child);
                input.Advance((int)(child.DataOffset - input.Position));
                long size = RequireSize(child);
                switch (child.Id)
                {
                    case 0xA3:
                    case 0xA0:
                        _ = Timestamp;
                        return child;
                    case 0xE7:
                        if (timestamp.HasValue || size > sizeof(ulong))
                        {
                            throw new InvalidDataException("The Matroska Cluster timestamp is invalid or duplicated.");
                        }
                        await input.RequireAsync(size, token).ConfigureAwait(false);
                        timestamp = EbmlInteger.ReadUnsigned(input.Available.Span[..(int)size], 0);
                        break;
                }
                await input.SkipAsync(size, token).ConfigureAwait(false);
            }
        }

        private void EnterSegmentChild(EbmlElement child)
        {
            Metadata.ReserveElement();
            if (child.Id is 0x18538067 or 0x1A45DFA3 || (child.Id < 0x10000000 && child.Id is not (0xEC or 0xBF)))
            {
                throw new InvalidDataException("The element is not valid at Matroska Segment level.");
            }
            ValidateChecksumPlacement(segment, child);
            input.Advance((int)(child.DataOffset - input.Position));
        }

        private void ValidateChecksumPlacement(EbmlElement parent, EbmlElement child)
        {
            if (child.Id == 0xBF && (input.Position != parent.DataOffset || child.DataSize != sizeof(uint)))
            {
                throw new InvalidDataException("A Matroska CRC-32 must be first and contain four bytes.");
            }
        }

        private void EndCluster()
        {
            if (!timestamp.HasValue)
            {
                throw new InvalidDataException("A Matroska Cluster requires a Timestamp.");
            }
            cluster = null;
            timestamp = null;
        }

        private static NotSupportedException RepeatedDeclaration() =>
            new("Sequential Matroska reading requires one Info and one Tracks declaration.");

        private static long RequireSize(EbmlElement element) => element.DataSize ??
            throw new InvalidDataException("Only Matroska Segment and Cluster may have unknown lengths.");

        public void Dispose() => Metadata.Dispose();
    }
}
