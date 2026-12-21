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

        private static async ValueTask<MatroskaDocument> ReadSegmentAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, MatroskaReadOptions options, MatroskaClusterDirectory? directory, CancellationToken token, bool cuesOnly = false)
        {
            MatroskaHeader header = await MatroskaHeaderReader.ReadAsync(source, allocator, options.MaxHeaderBytes, token).ConfigureAwait(false);
            MatroskaElementBudget elementBudget = new(options.MaxElements);
            using MatroskaSegmentReader segments = new(source, allocator, header.MaximumSizeWidth, elementBudget);
            using MatroskaMetadataReader metadata = new(source, allocator, options.MetadataLimits, header.MaximumSizeWidth, elementBudget);
            EbmlElement segment = await segments.ReadRootAsync(header.BodyOffset, token).ConfigureAwait(false);
            EbmlElement? infoElement = null;
            EbmlElement? tracksElement = null;
            MatroskaSegmentMetadata? info = null;
            IReadOnlyList<MatroskaTrack>? tracks = null;
            IReadOnlyList<MatroskaAttachmentInfo>? attachments = null;
            List<MediaTag> segmentTags = [];
            MatroskaMetadataByteBudget byteBudget = new(options.MaxMetadataBytes);
            MatroskaElementBudget indexBudget = new(options.MaxElements);
            MatroskaPacketIndexBuilder? builder = null;
            MatroskaCodecConfiguration[]? configurations = null;
            long? earlyCluster = null;
            long? cueOffset = null;
            bool readCues = false;
            try
            {
                long offset = segment.DataOffset;
                while (await segments.ReadChildAsync(segment, offset, token,
                    resolveClusterEnd: builder is null || options.VerifyMediaChecksums).ConfigureAwait(false) is EbmlElement child)
                {
                    indexBudget.Reserve();
                    if (child.Id is 0x1549A966 or 0x1654AE6B or 0x1254C367)
                    {
                        byteBudget.Reserve(child.DataSize!.Value);
                    }
                    switch (child.Id)
                    {
                        case 0x114D9B74 when cuesOnly && cueOffset is null:
                            cueOffset = await LocateCuesAsync(metadata, segment, child, token).ConfigureAwait(false);
                            break;
                        case 0x1549A966:
                            if (infoElement is EbmlElement originalInfo)
                            {
                                await RequireIdenticalAsync(source, allocator, originalInfo, child, token).ConfigureAwait(false);
                            }
                            else
                            {
                                info = await MatroskaInfoReader.ReadMetadataAsync(metadata, child, token).ConfigureAwait(false);
                                infoElement = child;
                            }
                            break;
                        case 0x1654AE6B:
                            if (tracksElement is EbmlElement originalTracks)
                            {
                                await RequireIdenticalAsync(source, allocator, originalTracks, child, token).ConfigureAwait(false);
                            }
                            else
                            {
                                tracks = await MatroskaTracksReader.ReadAsync(metadata, child, token).ConfigureAwait(false);
                                tracksElement = child;
                                configurations = await MatroskaCodecReader.ReadDeclaredAsync(source, allocator, tracks,
                                    options.MaxCodecConfigurationBytes, options.MaxTotalCodecConfigurationBytes, token).ConfigureAwait(false);
                                if (directory is not null) { break; }
                                builder = new(source, allocator, tracks, options.IndexOptions, options.MetadataLimits,
                                    header.MaximumSizeWidth, indexBudget, configurations, token);
                                if (earlyCluster is long start)
                                {
                                    // The first walk already charged these Segment entries to both element budgets.
                                    using MatroskaSegmentReader earlier = new(source, allocator, header.MaximumSizeWidth);
                                    await builder.ReadClustersAsync(earlier, segment with { EndOffset = offset }, start, token).ConfigureAwait(false);
                                }
                            }
                            break;
                        case 0x1C53BB6B when directory is not null:
                            await directory.ReadCuesAsync(source, allocator, segment, offset, child, header.MaximumSizeWidth,
                                options, elementBudget, token).ConfigureAwait(false);
                            readCues = true;
                            break;
                        case 0x1F43B675:
                            if (directory is not null)
                            {
                                directory.Add(offset, child);
                                if (cuesOnly && !readCues && cueOffset is long target && target > offset &&
                                    target < (segment.EndOffset ?? source.Length) && info is not null && tracks is not null &&
                                    !options.VerifyMediaChecksums)
                                {
                                    EbmlElement? located = await segments.ReadChildAsync(segment, target, token).ConfigureAwait(false);
                                    if (located is not { Id: 0x1C53BB6B } cues)
                                    {
                                        throw new InvalidDataException("The Matroska SeekHead does not point to Cues.");
                                    }
                                    await directory.ReadCuesAsync(source, allocator, segment, target, cues, header.MaximumSizeWidth,
                                        options, elementBudget, token).ConfigureAwait(false);
                                    readCues = true;
                                }
                                break;
                            }
                            if (builder is null)
                            {
                                earlyCluster ??= offset;
                                break;
                            }
                            offset = await builder.ReadClusterAsync(child, segment, token).ConfigureAwait(false);
                            continue;
                        case 0xBF:
                            if (offset != segment.DataOffset || child.DataSize != sizeof(uint))
                            {
                                throw new InvalidDataException("A Segment CRC-32 must be first and contain four bytes.");
                            }
                            if (options.VerifyMediaChecksums)
                            {
                                await metadata.ReadChildAsync(segment with { EndOffset = segment.EndOffset ?? source.Length }, offset, token).ConfigureAwait(false);
                            }
                            break;
                        case 0x1941A469:
                            if (attachments is not null)
                            {
                                throw new InvalidDataException("Matroska Attachments must not be repeated.");
                            }
                            attachments = await MatroskaAttachmentsReader.ReadAsync(metadata, child, options.MaxAttachments,
                                byteBudget, options.VerifyMediaChecksums, token).ConfigureAwait(false);
                            break;
                        case 0x1254C367:
                            await MatroskaTagsReader.ReadSegmentTagsAsync(metadata, child, segmentTags, token).ConfigureAwait(false);
                            break;
                    }
                    if (cuesOnly && readCues && directory!.Count != 0 && info is not null && tracks is not null &&
                        !options.VerifyMediaChecksums) { break; }
                    offset = child.EndOffset!.Value;
                }
                long padding = await segments.VerifyDocumentEndAsync(segment, token, options.AllowTrailingZeroPadding).ConfigureAwait(false);
                if (padding != 0)
                {
                    options.WarningHandler?.Invoke($"Ignored {padding} trailing zero bytes outside the Matroska Segment.");
                }
                MatroskaSegmentMetadata metadataInfo = info ?? throw new InvalidDataException("Matroska Info is missing.");
                if (segmentTags.Count != 0)
                {
                    metadataInfo = metadataInfo with { Tags = metadataInfo.Tags.Concat(segmentTags).ToArray() };
                }
                if (tracks is null || configurations is null)
                {
                    throw new InvalidDataException("Matroska Tracks is missing.");
                }
                return new(header, segment, builder?.Complete(token), configurations, metadataInfo, tracks,
                    attachments ?? Array.Empty<MatroskaAttachmentInfo>());
            }
            finally
            {
                builder?.Dispose();
            }
        }

        private static async ValueTask RequireIdenticalAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            EbmlElement first, EbmlElement next, CancellationToken token)
        {
            if (first.DataSize != next.DataSize)
            {
                throw new NotSupportedException("Differently encoded recurring Matroska metadata is not supported.");
            }
            const int compareBytes = 4096;
            using WritableMediaBuffer storage = allocator.Allocate(2 * compareBytes);
            long offset = 0;
            long length = first.DataSize!.Value;
            while (offset < length)
            {
                int count = (int)Math.Min(compareBytes, length - offset);
                Memory<byte> original = storage.Memory[..count];
                Memory<byte> repeated = storage.Memory.Slice(compareBytes, count);
                await source.ReadRequiredAtAsync(first.DataOffset + offset, original, token).ConfigureAwait(false);
                await source.ReadRequiredAtAsync(next.DataOffset + offset, repeated, token).ConfigureAwait(false);
                if (!original.Span.SequenceEqual(repeated.Span))
                {
                    throw new NotSupportedException("Differently encoded recurring Matroska metadata is not supported.");
                }
                offset += count;
            }
        }

        internal static ContainerInfo CreateInfo(MatroskaSegmentMetadata metadata, IReadOnlyList<MatroskaTrack> tracks,
            MatroskaPacketIndex? index, string documentType)
        {
            MatroskaSegmentInfo info = metadata.Info;
            MediaDuration? declared = info.Duration is double ticks ? MatroskaTrackClock.GetSegmentDuration(ticks, info.TimestampScale) : null;
            MediaDateTimeTag[] dates = [];
            if (info.DateNanoseconds is long nanoseconds)
            {
                DateTime epoch = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                long calendarTicks = decimal.ToInt64(decimal.Round(nanoseconds / 100m, 0, MidpointRounding.ToEven));
                dates = [new("matroska", "DateUTC", epoch.AddTicks(calendarTicks), "Segment/Info")];
            }
            ContainerStreamInfo[] streams = new ContainerStreamInfo[tracks.Count];
            for (int stream = 0; stream < tracks.Count; stream++)
            {
                MatroskaTrack track = tracks[stream];
                MediaTag[] tags = track.Labels.Name is string name ?
                    [new("matroska", "Name", name, sourcePath: "Segment/Tracks/TrackEntry")] : [];
                ContainerPacketIndexInfo? packetIndex = null;
                if (index is not null)
                {
                    long count = index.GetPacketCount(stream);
                    MediaDuration? duration = count == 0 ? new(0, MatroskaTrackClock.TimeBase) : null;
                    packetIndex = new(count, index.GetPayloadBytes(stream), duration);
                }
                FrameRate? nominalRate = track.Type == 1 &&
                    track.Timing.DefaultDurationNanoseconds is ulong period && period != 0
                    ? new(1_000_000_000, period) : null;
                streams[stream] = new(stream, null, tags, packetIndex,
                    track.Labels.LanguageBcp47 ?? track.Labels.Language, null, null, nominalRate, ReadPcmBitRate(track));
            }
            return new(documentType, declared, metadata.Tags, streams, dates);
        }

        private static long? ReadPcmBitRate(MatroskaTrack track)
        {
            if (track.CodecId is not ("A_PCM/INT/LIT" or "A_PCM/INT/BIG" or "A_PCM/FLOAT/IEEE") ||
                track.Audio is not MatroskaAudioSettings audio || audio.BitDepth is not (8 or 16 or 24 or 32 or 64) ||
                audio.SamplingFrequency is < 1 or > int.MaxValue || audio.SamplingFrequency != Math.Truncate(audio.SamplingFrequency))
            {
                return null;
            }
            Int128 rate = (Int128)(int)audio.SamplingFrequency * audio.Channels * audio.BitDepth.Value;
            return rate > 0 && rate <= long.MaxValue ? (long)rate : null;
        }
    }
}
