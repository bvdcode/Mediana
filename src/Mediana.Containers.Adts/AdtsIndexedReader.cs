// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Id3;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.Formats.Metadata;
using Mediana.IO;

namespace Mediana.Containers.Adts
{
    /// <summary>Indexes frame headers without reading compressed payloads. Borrows a complete immutable random-access source.
    /// Reads preserve the source cursor; indexed reads also preserve the reader cursor.
    /// Transport packets preserve all raw blocks; optional single-block projection retains protection as side data.</summary>
    public partial class AdtsIndexedReader : IIndexedPrerollReader, IIndexedPacketTimingReader,
        IIndexedPresentationTimingReader, IIndexedPacketRangeReader, IAdtsPictureReader
    {
        private readonly IRandomAccessByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly List<AdtsFrameLocation> locations;
        private readonly Dictionary<int, (long Offset, int Length)>? timedTags;
        private readonly AdtsPacketFraming framing;
        private readonly Id3Tag? leadingTag;
        private int cursor;
        private bool disposed;
        private int busy;

        Id3Tag? IAdtsPictureReader.LeadingTag
        {
            get
            {
                RequireActive();
                return leadingTag;
            }
        }

        private AdtsIndexedReader(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            AdtsFrameHeader first, List<AdtsFrameLocation> locations, AdtsPacketFraming framing,
            Id3Tag? leadingTag, Id3v1Metadata? trailer, long payload, long blockCount,
            Dictionary<int, (long Offset, int Length)>? timedTags)
        {
            this.source = source;
            this.allocator = allocator;
            this.locations = locations;
            this.timedTags = timedTags;
            this.framing = framing;
            FirstFrame = first;
            this.leadingTag = leadingTag;
            TimeBase clock = new(1, first.SampleRate);
            MediaDuration duration = new(blockCount * AdtsFrameValidation.SamplesPerFrame, clock);
            Streams = Array.AsReadOnly(new[] { new EncodedStreamInfo(0, MediaKind.Audio, AacConfiguration.CodecId,
                AdtsPacketFactory.GetFormat(framing), clock, first.ToAudioSpecificConfig(),
                codedDuration: duration) });
            Info = new("adts", null, AdtsMetadata.Tags(leadingTag, trailer),
                [new(0, packetIndex: new(locations.Count, payload, duration))], null, null, duration);
        }

        public AdtsFrameHeader FirstFrame { get; }
        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        public static ValueTask<AdtsIndexedReader> OpenAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default) =>
            OpenAsync(source, allocator, new AdtsReaderOptions(), cancellationToken);

        public static async ValueTask<AdtsIndexedReader> OpenAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, AdtsReaderOptions options, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            long length = source.Length ?? throw new NotSupportedException("ADTS indexing requires a known source length.");
            if (length < AdtsFrameHeader.ByteLength) { throw new InvalidDataException("The ADTS source is empty or truncated."); }
            cancellationToken.ThrowIfCancellationRequested();
            using WritableMediaBuffer scratch = allocator.Allocate(AdtsFrameHeader.ByteLength);
            await source.ReadExactlyAtAsync(0, scratch.Memory, cancellationToken).ConfigureAwait(false);
            Id3Tag? leading = null;
            bool complete = false;
            try
            {
                if (Id3TagHeader.HasSignature(scratch.Memory.Span))
                {
                    await using RandomAccessCursorByteSource cursor = new(source, AdtsFrameHeader.ByteLength, leaveOpen: true);
                    leading = await AdtsMetadata.ReadTagsAsync(cursor, scratch.Memory, allocator, options.MetadataLimits, cancellationToken)
                        .ConfigureAwait(false);
                }
                AdtsIndexedReader reader = await IndexAsync(source, allocator, options, length, leading, scratch.Memory,
                    cancellationToken).ConfigureAwait(false);
                complete = true;
                return reader;
            }
            finally
            {
                if (!complete)
                {
                    leading?.Dispose();
                }
            }
        }

        private static async ValueTask<AdtsIndexedReader> IndexAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            AdtsReaderOptions options, long length, Id3Tag? leading, Memory<byte> scratch, CancellationToken token)
        {
            List<AdtsFrameLocation> locations = [];
            Dictionary<int, (long Offset, int Length)>? timedTags = null;
            Id3ReadLimits metadataLimits = leading?.RemainingLimits ?? options.MetadataLimits;
            long position = leading?.EncodedBytes ?? 0;
            long blocks = 0;
            long payload = 0;
            bool raw = options.PacketFraming == AdtsPacketFraming.RawAccessUnit;
            Id3v1Metadata? trailer = null;
            AdtsFrameHeader first = AdtsFrameHeader.Read(scratch.Span);
            AdtsFrameHeader header = first;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                AdtsFrameValidation.RequireConfiguration(first, header, options.PacketFraming);
                if (header.FrameBytes > length - position)
                {
                    throw new InvalidDataException("The ADTS frame extends beyond the source.");
                }
                int skip = raw ? header.HeaderBytes : 0;
                int size = header.FrameBytes - skip;
                locations.Add(new(position + skip, size, blocks, header));
                blocks += header.RawDataBlockCount;
                payload += size;
                position += header.FrameBytes;
                if (position == length)
                {
                    break;
                }
                if (length - position < AdtsFrameHeader.ByteLength)
                {
                    throw new InvalidDataException("The final ADTS header is truncated.");
                }
                await source.ReadExactlyAtAsync(position, scratch, token).ConfigureAwait(false);
                if (length - position == Id3v1Metadata.EncodedBytes && Id3v1Metadata.HasSignature(scratch.Span))
                {
                    await using RandomAccessCursorByteSource cursor = new(source, position + AdtsFrameHeader.ByteLength, leaveOpen: true);
                    trailer = await AdtsMetadata.ReadTrailerAsync(cursor, scratch, allocator,
                        metadataLimits.MaximumBytes, token).ConfigureAwait(false);
                    break;
                }
                if (Id3TagHeader.HasSignature(scratch.Span))
                {
                    await using RandomAccessCursorByteSource cursor = new(source, position + AdtsFrameHeader.ByteLength, leaveOpen: true);
                    using Id3Tag tags = await AdtsMetadata.ReadTagsAsync(cursor, scratch, allocator, metadataLimits,
                        token, sourceOffset: position).ConfigureAwait(false);
                    timedTags ??= [];
                    timedTags.Add(locations.Count, (position, checked((int)tags.EncodedBytes)));
                    metadataLimits = tags.RemainingLimits;
                    position += tags.EncodedBytes;
                }
                header = AdtsFrameHeader.Read(scratch.Span);
            }
            token.ThrowIfCancellationRequested();
            return new(source, allocator, first, locations, options.PacketFraming, leading, trailer, payload, blocks, timedTags);
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                RequireActive();
                cancellationToken.ThrowIfCancellationRequested();
                if (cursor == locations.Count) { return null; }
                MediaPacket packet = await ReadCoreAsync(cursor, cancellationToken).ConfigureAwait(false);
                cursor++;
                return packet;
            }
            finally { Exit(); }
        }

        public async ValueTask<MediaPacket> ReadPacketAtAsync(int streamIndex, long packetIndex,
            CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                int index = RequirePacket(streamIndex, packetIndex);
                return await ReadCoreAsync(index, cancellationToken).ConfigureAwait(false);
            }
            finally { Exit(); }
        }

        private async ValueTask<MediaPacket> ReadCoreAsync(int index, CancellationToken token)
        {
            AdtsFrameLocation location = locations[index];
            using MediaPacketSideData? metadata = timedTags is not null && timedTags.TryGetValue(index, out (long Offset, int Length) tags)
                ? await ReadTimedTagsAsync(tags.Offset, tags.Length, token).ConfigureAwait(false)
                : null;
            int prefixBytes = framing == AdtsPacketFraming.RawAccessUnit && location.HasCrc
                ? AdtsPacketProtection.PrefixByteLength : 0;
            using WritableMediaBuffer writable = allocator.AllocateForOverwrite(location.ByteLength + prefixBytes);
            await source.ReadExactlyAtAsync(location.Offset - prefixBytes, writable.Memory, token).ConfigureAwait(false);
            MediaTimestamp timestamp = new(location.SampleOffset, Streams[0].TimeBase);
            MediaDuration duration = new(location.RawDataBlockCount * AdtsFrameValidation.SamplesPerFrame, timestamp.TimeBase);
            return AdtsPacketFactory.Create(writable, location.HasCrc, timestamp, duration, framing, metadata);
        }

        private async ValueTask<MediaPacketSideData> ReadTimedTagsAsync(long offset, int length, CancellationToken token)
        {
            using WritableMediaBuffer writable = allocator.AllocateForOverwrite(length);
            await source.ReadExactlyAtAsync(offset, writable.Memory, token).ConfigureAwait(false);
            using MediaBuffer data = writable.Publish();
            return new(TimedId3.SideDataKind, data);
        }

        private MediaTimestamp Timestamp(int index) => new(locations[index].SampleOffset, Streams[0].TimeBase);
        private MediaDuration Duration(int index) => new(locations[index].RawDataBlockCount * AdtsFrameValidation.SamplesPerFrame, Streams[0].TimeBase);

        private void RequireActive() => ObjectDisposedException.ThrowIf(disposed, this);

        private int RequireStream(int streamIndex)
        {
            RequireActive();
            if (streamIndex != 0) { throw new ArgumentOutOfRangeException(nameof(streamIndex)); }
            return locations.Count;
        }

        private int RequirePacket(int streamIndex, long packetIndex)
        {
            int count = RequireStream(streamIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(packetIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(packetIndex, count);
            return (int)packetIndex;
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent ADTS reader operations are not supported.");
            }
        }

        private void Exit() => Volatile.Write(ref busy, 0);

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                leadingTag?.Dispose();
                timedTags?.Clear();
                locations.Clear();
                locations.Capacity = 0;
            }
            finally { Exit(); }
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
