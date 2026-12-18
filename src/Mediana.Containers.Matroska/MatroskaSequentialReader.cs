// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    /// <summary>Reads one Matroska or WebM segment in storage order. Info and Tracks must precede media.
    /// Borrows the input. The caller owns returned packets. Operations and disposal must not overlap.
    /// A read failure after consumption begins terminates this reader.</summary>
    public class MatroskaSequentialReader : IContainerReader, IContainerStreamMetadataProvider
    {
        private readonly MatroskaSequentialInput input;
        private readonly MatroskaSequentialDocument document;
        private readonly MediaBufferAllocator allocator;
        private readonly MatroskaReadOptions options;
        private readonly MatroskaBlockFraming framing;
        private readonly int prefixBytes;
        private MatroskaBlockReader? blocks;
        private readonly MatroskaBlockRules rules;
        private readonly MatroskaIndexTable<MatroskaAudioFrameTiming> lace;
        private readonly MatroskaSequentialTrack[] tracks;
        private readonly EncodedStreamInfo[] streams;
        private Queue<MediaPacket>? prefetched;
        private readonly Dictionary<ulong, MatroskaSequentialTrack>? byNumber;
        private MatroskaBlockAdditionsReader? additions;
        private MatroskaSequentialTrack? current;
        private MatroskaBlockHeader header;
        private MatroskaBlockGroup group;
        private MatroskaFrameRange singleFrame;
        private int blockCount;
        private int frameIndex;
        private int blockBytes;
        private int busy;
        private bool ended;
        private bool faulted;
        private bool disposed;

        private MatroskaSequentialReader(MatroskaSequentialInput input, MediaBufferAllocator allocator, MatroskaReadOptions options,
            MatroskaSequentialDocument document, MatroskaSegmentMetadata info, IReadOnlyList<MatroskaTrack> declarations,
            MatroskaCodecConfiguration[] configurations, ContainerStreamSelection? selection, CancellationToken token, out int unresolved)
        {
            this.input = input;
            this.allocator = allocator;
            this.options = options;
            this.document = document;
            rules = new(options.IndexOptions);
            lace = new(new(allocator, options.MaxIndexBytes));
            tracks = new MatroskaSequentialTrack[declarations.Count];
            streams = new EncodedStreamInfo[tracks.Length];
            unresolved = 0;
            int? selectedIndex = selection?.StreamIndex;
            for (int i = 0; i < tracks.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                MatroskaTrack track = declarations[i];
                streams[i] = configurations[i].Stream;
                if (selection?.Kind == streams[i].Kind)
                {
                    selectedIndex ??= i;
                }
                bool selected = selection is null || (selection.Kind == streams[i].Kind && selectedIndex == i);
                tracks[i] = new(track, configurations[i], info.Info.TimestampScale, lace, selected, token);
                if (track.Number != (ulong)i + 1)
                {
                    (byNumber ??= []).Add(track.Number, tracks[i]);
                }
                if (tracks[i].NeedsFirstFrame)
                {
                    unresolved++;
                }
                prefixBytes = Math.Max(prefixBytes, tracks[i].Audio?.PrefixBytes ?? 0);
            }
            Info = MatroskaReader.CreateInfo(info, declarations, null, document.Header.DocumentType);
            Streams = Array.AsReadOnly(streams);
            framing = new(options.MaxBlockHeaderBytes, options.MaxFrameBytes, options.ValidationMode);
        }

        private MatroskaBlockReader Blocks => blocks ??= new(input, allocator, options.IndexOptions, prefixBytes);

        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        public static ValueTask<MatroskaSequentialReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            MatroskaReadOptions? options = null, CancellationToken cancellationToken = default) =>
            OpenAsync(source, allocator, options, null, cancellationToken);

        internal static async ValueTask<MatroskaSequentialReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            MatroskaReadOptions? options, ContainerStreamSelection? selection, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            if (options.VerifyMediaChecksums)
            {
                throw new NotSupportedException("Verification of complete Matroska media checksums requires indexed opening.");
            }
            MatroskaSequentialInput input = new(source, allocator);
            MatroskaSequentialDocument? document = null;
            MatroskaSequentialReader? reader = null;
            bool success = false;
            try
            {
                document = await MatroskaSequentialDocument.OpenAsync(input, allocator, options, cancellationToken).ConfigureAwait(false);
                (MatroskaSegmentMetadata info, IReadOnlyList<MatroskaTrack> tracks, MatroskaCodecConfiguration[] configurations) =
                    await document.ReadDeclarationsAsync(allocator, cancellationToken).ConfigureAwait(false);
                reader = new(input, allocator, options, document, info, tracks, configurations, selection, cancellationToken, out int unresolved);
                if (unresolved != 0)
                {
                    await reader.ResolveHeadersAsync(unresolved, cancellationToken).ConfigureAwait(false);
                }
                success = true;
                return reader;
            }
            finally
            {
                if (!success)
                {
                    if (reader is not null)
                    {
                        await reader.DisposeAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        document?.Dispose();
                        await input.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }
        }

        private async ValueTask ResolveHeadersAsync(int unresolved, CancellationToken token)
        {
            Queue<MediaPacket> packets = new();
            try
            {
                while (unresolved > 0)
                {
                    packets.EnsureCapacity(checked(packets.Count + 1));
                    MediaPacket packet = await ReadPacketAsync(token).ConfigureAwait(false)
                        ?? throw new InvalidDataException("A Matroska MPEG audio track has no first frame.");
                    packets.Enqueue(packet);
                    int index = packet.StreamIndex;
                    MatroskaCodecConfiguration configuration = tracks[index].Configuration;
                    if (configuration.MpegAudioHeader.HasValue && streams[index].Configuration.IsEmpty)
                    {
                        streams[index] = configuration.Stream;
                        unresolved--;
                    }
                }
                prefetched = packets;
            }
            finally
            {
                if (prefetched is null)
                {
                    DisposePackets(packets);
                }
            }
        }

        private static void DisposePackets(Queue<MediaPacket> packets)
        {
            while (packets.TryDequeue(out MediaPacket? packet))
            {
                packet.Dispose();
            }
        }

        public StreamMetadata? GetStreamMetadata(int streamIndex)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(streamIndex, tracks.Length);
                return tracks[streamIndex].Metadata;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                cancellationToken.ThrowIfCancellationRequested();
                if (faulted)
                {
                    throw new InvalidOperationException("A previous Matroska read failed after stream consumption began.");
                }
                if (prefetched is not null && prefetched.TryDequeue(out MediaPacket? queued))
                {
                    if (prefetched.Count == 0)
                    {
                        prefetched = null;
                    }
                    return queued;
                }
                if (ended)
                {
                    return null;
                }
                faulted = true;
                if (current is null)
                {
                    EbmlElement? child = await document.NextBlockAsync(cancellationToken).ConfigureAwait(false);
                    if (child is not EbmlElement block)
                    {
                        foreach (MatroskaSequentialTrack track in tracks)
                        {
                            track.Audio?.Complete();
                        }
                        rules.ReportWarnings();
                        ended = true;
                        faulted = false;
                        return null;
                    }
                    if (blockCount == options.MaxBlocks)
                    {
                        throw new NotSupportedException("Matroska exceeds the configured block count.");
                    }
                    blockCount++;
                    await BeginBlockAsync(block, cancellationToken).ConfigureAwait(false);
                }
                MatroskaSequentialTrack active = current!;
                EncodedStreamInfo stream = active.Configuration.Stream;
                MatroskaFrameRange frame = header.FrameCount == 1 ? singleFrame : Blocks.GetFrame(frameIndex);
                int relative = checked((int)(frame.Offset - input.Position));
                MatroskaAudioFrameTiming? audio = null;
                if (active.Audio is MatroskaAudioTimingBuilder builder)
                {
                    audio = lace.Count > 0 ? lace.Get(frameIndex) :
                        builder.ReadSingleFrame(input.Available.Span.Slice(relative, frame.Length));
                    if (builder.Configuration.MpegAudioHeader.HasValue)
                    {
                        active.ValidateMpegFrame(input.Available.Span.Slice(relative, frame.Length));
                    }
                }
                else if (header.IsInvisible || MatroskaVideoVisibility.PrefixBytes(stream.CodecId) > 0)
                {
                    MatroskaVideoVisibility.ReadBuffered(input.Available.Span.Slice(relative, frame.Length),
                        stream.CodecId, header.IsInvisible);
                }
                MatroskaPacketTiming timing = active.GetTiming(document.Timestamp, header, group, frameIndex, audio);
                int offset = input.Start + relative;
                EbmlElement? extra = !header.IsSimpleBlock && frameIndex == 0 ? group.Extensions.BlockAdditions : null;
                MediaPacket packet = extra.HasValue || audio is { DiscardedSamples: not 0 }
                    ? await ReadWithSideDataAsync(active, offset, frame.Length, timing, extra, audio, cancellationToken).ConfigureAwait(false)
                    : CreatePacket(stream.StreamIndex, offset, frame.Length, timing, null);
                if (++frameIndex == header.FrameCount)
                {
                    input.Advance(blockBytes);
                    current = null;
                }
                faulted = false;
                return packet;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private async ValueTask BeginBlockAsync(EbmlElement block, CancellationToken token)
        {
            long size = block.DataSize!.Value;
            if (size > int.MaxValue)
            {
                throw new NotSupportedException("A sequential Matroska block exceeds the addressable buffer size.");
            }
            if (block.Id == 0xA3)
            {
                if (input.Available.Length < MatroskaBlockFraming.MaximumUnlacedHeaderBytes && input.Available.Length < size)
                {
                    await input.RequireAsync(Math.Min(MatroskaBlockFraming.MaximumUnlacedHeaderBytes, size), token).ConfigureAwait(false);
                }
                if (size < 4 || EbmlInteger.GetWidth(input.Available.Span[0]) > 8)
                {
                    throw new InvalidDataException("The Matroska SimpleBlock header is invalid.");
                }
                if (!framing.TryReadSingleFrame(block, input.Available.Span, out header))
                {
                    await input.RequireAsync(size, token).ConfigureAwait(false);
                    header = await Blocks.ReadAsync(block, token, input.Available).ConfigureAwait(false);
                }
            }
            else
            {
                await input.RequireAsync(size, token).ConfigureAwait(false);
                group = await MatroskaBlockGroupReader.ReadAsync(document.Metadata, Blocks, block, token).ConfigureAwait(false);
                header = group.Header;
            }
            SelectTrack(block);
            if (size > input.Available.Length)
            {
                await input.RequireAsync(size, token).ConfigureAwait(false);
            }
            long? padding = header.IsSimpleBlock ? null : group.Extensions.DiscardPaddingNanoseconds;
            if (current!.Audio is MatroskaAudioTimingBuilder builder && (header.FrameCount > 1 || padding is not (null or 0)))
            {
                await builder.AddBlockAsync(Blocks, header.FrameCount, padding, token).ConfigureAwait(false);
            }
        }

        private void SelectTrack(EbmlElement block)
        {
            ulong number = header.TrackNumber;
            if (number - 1 < (ulong)tracks.Length && tracks[(int)number - 1].Track.Number == number)
            {
                current = tracks[(int)number - 1];
            }
            else if (byNumber is null || !byNumber.TryGetValue(number, out current))
            {
                throw new InvalidDataException("A Matroska block references an undeclared track number.");
            }
            current.BeginBlock(rules, header, group);
            if (header.FrameCount == 1)
            {
                long end = (header.IsSimpleBlock ? block : group.Block).EndOffset!.Value;
                singleFrame = new(header.PayloadOffset, (int)(end - header.PayloadOffset));
            }
            blockBytes = checked((int)block.DataSize!.Value);
            frameIndex = 0;
            lace.Rewind();
        }

        private MediaPacket CreatePacket(int stream, int offset, int length, MatroskaPacketTiming timing,
            IReadOnlyList<MediaPacketSideData>? sideData) =>
            new(stream, input.Buffer, offset, length, timing.PresentationTime, null, timing.Duration, timing.IsKeyFrame, sideData)
            {
                StoredPresentationNanoseconds = timing.StoredPresentationNanoseconds
            };

        private async ValueTask<MediaPacket> ReadWithSideDataAsync(MatroskaSequentialTrack active, int offset, int length,
            MatroskaPacketTiming timing, EbmlElement? extra, MatroskaAudioFrameTiming? audio, CancellationToken token)
        {
            List<MediaPacketSideData> data = [];
            try
            {
                if (extra is EbmlElement element)
                {
                    additions ??= new(input, allocator, options.MaxFrameBytes, options.MetadataLimits, document.Header.MaximumSizeWidth);
                    MatroskaTrack track = active.Track;
                    bool implicitAllowed = document.Header.DocumentType == "webm" && options.ValidationMode.AllowsRecovery() &&
                        track.CodecId == "V_VP9" && track.MaximumBlockAdditionId == 0;
                    bool recovered = await additions.ReadAsync(element, active.AdditionLimit, track.Video?.AlphaMode == 1,
                        implicitAllowed, data, token).ConfigureAwait(false);
                    if (recovered && !active.ReportedImplicitAddition)
                    {
                        options.WarningHandler?.Invoke($"Accepted WebM ITU-T T.35 BlockAddID 4 on track {track.Number} without a positive MaxBlockAdditionID.");
                        active.ReportedImplicitAddition = true;
                    }
                }
                if (audio?.CreatePadding(active.Configuration.Stream.Format, allocator) is MediaPacketSideData padding)
                {
                    data.Add(padding);
                }
                return CreatePacket(active.Configuration.Stream.StreamIndex, offset, length, timing, data);
            }
            finally
            {
                foreach (MediaPacketSideData item in data)
                {
                    item.Dispose();
                }
            }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent Matroska reader operations are not supported.");
            }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                if (prefetched is not null)
                {
                    DisposePackets(prefetched);
                    prefetched = null;
                }
                blocks?.Dispose();
                document.Dispose();
                additions?.Dispose();
                lace.Dispose();
                GC.SuppressFinalize(this);
                return input.DisposeAsync();
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }
    }
}
