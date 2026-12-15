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
        private readonly MatroskaBlockReader blocks;
        private readonly MatroskaBlockRules rules;
        private readonly MatroskaVideoVisibility visibility;
        private readonly MatroskaIndexTable<MatroskaAudioFrameTiming> lace;
        private readonly MatroskaSequentialTrack[] tracks;
        private readonly Dictionary<ulong, MatroskaSequentialTrack> byNumber;
        private MatroskaBlockAdditionsReader? additions;
        private MatroskaSequentialTrack? current;
        private MatroskaBlockGroup group;
        private int blockCount;
        private int frameIndex;
        private int blockBytes;
        private int busy;
        private bool ended;
        private bool faulted;
        private bool disposed;

        private MatroskaSequentialReader(MatroskaSequentialInput input, MediaBufferAllocator allocator, MatroskaReadOptions options,
            MatroskaSequentialDocument document, MatroskaSegmentMetadata info, IReadOnlyList<MatroskaTrack> declarations,
            MatroskaCodecConfiguration[] configurations, CancellationToken token)
        {
            this.input = input;
            this.allocator = allocator;
            this.options = options;
            this.document = document;
            rules = new(options.IndexOptions);
            lace = new(new(allocator, options.MaxIndexBytes));
            tracks = new MatroskaSequentialTrack[declarations.Count];
            byNumber = new(tracks.Length);
            MatroskaTrackInfo[] descriptions = new MatroskaTrackInfo[tracks.Length];
            int prefix = 0;
            for (int i = 0; i < tracks.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                MatroskaTrack track = declarations[i];
                tracks[i] = new(track, configurations[i], info.Info.TimestampScale, lace, token);
                byNumber.Add(track.Number, tracks[i]);
                descriptions[i] = new(track, configurations[i].Stream);
                prefix = Math.Max(prefix, tracks[i].Audio?.PrefixBytes ??
                    MatroskaVideoVisibility.PrefixBytes(configurations[i].Stream.CodecId));
            }
            Info = MatroskaReader.CreateInfo(info, descriptions, null, document.Header.DocumentType);
            Streams = Array.AsReadOnly(configurations.Select(item => item.Stream).ToArray());
            visibility = new(input, allocator);
            blocks = new(input, allocator, options.IndexOptions, prefix);
        }

        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        public static async ValueTask<MatroskaSequentialReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            MatroskaReadOptions? options = null, CancellationToken cancellationToken = default)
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
            bool success = false;
            try
            {
                document = await MatroskaSequentialDocument.OpenAsync(input, allocator, options, cancellationToken).ConfigureAwait(false);
                (MatroskaSegmentMetadata info, IReadOnlyList<MatroskaTrack> tracks, MatroskaCodecConfiguration[] configurations) =
                    await document.ReadDeclarationsAsync(allocator, cancellationToken).ConfigureAwait(false);
                MatroskaSequentialReader reader = new(input, allocator, options, document, info, tracks, configurations, cancellationToken);
                success = true;
                return reader;
            }
            finally
            {
                if (!success)
                {
                    document?.Dispose();
                    await input.DisposeAsync().ConfigureAwait(false);
                }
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
                    await BeginBlockAsync(block, cancellationToken).ConfigureAwait(false);
                }
                MatroskaSequentialTrack active = current!;
                EncodedStreamInfo stream = active.Configuration.Stream;
                MatroskaFrameRange frame = blocks.GetFrame(frameIndex);
                int relative = checked((int)(frame.Offset - input.Position));
                MatroskaAudioFrameTiming? audio = null;
                if (active.Audio is MatroskaAudioTimingBuilder builder)
                {
                    audio = lace.Count > 0 ? lace.Get(frameIndex) :
                        builder.ReadSingleFrame(input.Available.Span.Slice(relative, frame.Length));
                }
                else if (group.Header.IsInvisible || MatroskaVideoVisibility.PrefixBytes(stream.CodecId) > 0)
                {
                    await visibility.IsVisibleAsync(blocks, frameIndex, stream.CodecId, group.Header.IsInvisible, cancellationToken).ConfigureAwait(false);
                }
                MatroskaPacketTiming timing = active.GetTiming(document.Timestamp, group, frameIndex, audio);
                int offset = input.Start + relative;
                MediaPacket packet = frameIndex == 0 && group.Extensions.BlockAdditions is EbmlElement extra
                    ? await ReadWithAdditionsAsync(active, offset, frame.Length, timing, extra, cancellationToken).ConfigureAwait(false)
                    : CreatePacket(stream.StreamIndex, offset, frame.Length, timing, null);
                if (++frameIndex == group.Header.FrameCount)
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
            if (blockCount == options.MaxBlocks)
            {
                throw new NotSupportedException("Matroska exceeds the configured block count.");
            }
            blockCount++;
            long size = block.DataSize!.Value;
            if (block.Id == 0xA3)
            {
                if (size > input.Available.Length)
                {
                    await input.RequireAsync(Math.Min(size, 1), token).ConfigureAwait(false);
                    int headerBytes = EbmlInteger.GetWidth(input.Available.Span[0]) + 3;
                    if (headerBytes > size || headerBytes > 11)
                    {
                        throw new InvalidDataException("The Matroska SimpleBlock header is invalid.");
                    }
                    await input.RequireAsync(headerBytes, token).ConfigureAwait(false);
                    if ((input.Available.Span[headerBytes - 1] & 6) != 0)
                    {
                        await input.RequireAsync(size, token).ConfigureAwait(false);
                    }
                }
                MatroskaBlockHeader header = await blocks.ReadAsync(block, token, input.Available).ConfigureAwait(false);
                group = new(block, header, false, default);
            }
            else
            {
                await input.RequireAsync(size, token).ConfigureAwait(false);
                group = await MatroskaBlockGroupReader.ReadAsync(document.Metadata, blocks, block, token).ConfigureAwait(false);
            }
            if (!byNumber.TryGetValue(group.Header.TrackNumber, out current))
            {
                throw new InvalidDataException("A Matroska block references an undeclared track number.");
            }
            current.BeginBlock(rules, group);
            if (size > input.Available.Length)
            {
                await input.RequireAsync(size, token).ConfigureAwait(false);
            }
            blockBytes = (int)size;
            frameIndex = 0;
            if (current.Audio is MatroskaAudioTimingBuilder builder)
            {
                lace.Rewind();
                if (group.Header.FrameCount > 1 || group.Extensions.DiscardPaddingNanoseconds is not (null or 0))
                {
                    await builder.AddBlockAsync(blocks, group.Header.FrameCount, group.Extensions.DiscardPaddingNanoseconds, token).ConfigureAwait(false);
                }
            }
        }

        private MediaPacket CreatePacket(int stream, int offset, int length, MatroskaPacketTiming timing,
            IReadOnlyList<MediaPacketSideData>? sideData) =>
            new(stream, input.Buffer, offset, length, timing.PresentationTime, null, timing.Duration, timing.IsKeyFrame, sideData)
            {
                StoredPresentationNanoseconds = timing.StoredPresentationNanoseconds
            };

        private async ValueTask<MediaPacket> ReadWithAdditionsAsync(MatroskaSequentialTrack active, int offset, int length,
            MatroskaPacketTiming timing, EbmlElement extra, CancellationToken token)
        {
            additions ??= new(input, allocator, options.MaxFrameBytes, options.MetadataLimits, document.Header.MaximumSizeWidth);
            List<MediaPacketSideData> data = [];
            try
            {
                MatroskaTrack track = active.Track;
                bool implicitAllowed = document.Header.DocumentType == "webm" && options.ValidationMode.AllowsRecovery() &&
                    track.CodecId == "V_VP9" && track.MaximumBlockAdditionId == 0;
                bool recovered = await additions.ReadAsync(extra, active.AdditionLimit, track.Video?.AlphaMode == 1,
                    implicitAllowed, data, token).ConfigureAwait(false);
                if (recovered && !active.ReportedImplicitAddition)
                {
                    options.WarningHandler?.Invoke($"Accepted WebM ITU-T T.35 BlockAddID 4 on track {track.Number} without a positive MaxBlockAdditionID.");
                    active.ReportedImplicitAddition = true;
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
                blocks.Dispose();
                document.Dispose();
                additions?.Dispose();
                visibility.Dispose();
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
