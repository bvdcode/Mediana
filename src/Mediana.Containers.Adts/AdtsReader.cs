// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Id3;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.Formats.Metadata;
using Mediana.IO;

namespace Mediana.Containers.Adts
{
    /// <summary>Forward-only ADTS reader. Borrows its source. Opening reads leading metadata and the first header.
    /// Transport packets preserve all raw blocks; optional single-block projection retains protection as side data.
    /// Midstream configuration changes and resynchronization are not supported.</summary>
    public class AdtsReader : IAdtsPictureReader
    {
        private readonly IByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly WritableMediaBuffer scratch;
        private readonly AdtsPacketFraming framing;
        private Id3Tag? leadingTag;
        private Id3ReadLimits metadataLimits;
        private long position;
        private AdtsFrameHeader? next;
        private long rawDataBlocks;
        private bool ended;
        private bool disposed;
        private bool faulted;
        private int busy;

        Id3Tag? IAdtsPictureReader.LeadingTag
        {
            get
            {
                RequireActive();
                return leadingTag;
            }
        }

        private AdtsReader(IByteSource source, MediaBufferAllocator allocator, AdtsReaderOptions options)
        {
            this.source = source;
            this.allocator = allocator;
            framing = options.PacketFraming;
            metadataLimits = options.MetadataLimits;
            scratch = allocator.Allocate(AdtsFrameHeader.ByteLength);
        }

        public AdtsFrameHeader FirstFrame { get; private set; }
        public ContainerInfo Info { get; private set; } = new("adts");
        public IReadOnlyList<EncodedStreamInfo> Streams { get; private set; } = [];
        /// <summary>Known only after EOF. Includes the decoder's priming and final padding.</summary>
        public MediaDuration? CodedDuration => ended ? new(checked(rawDataBlocks * AdtsFrameValidation.SamplesPerFrame), Streams[0].TimeBase) : null;

        public static ValueTask<AdtsReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default) => OpenAsync(source, allocator, new AdtsReaderOptions(), cancellationToken);

        public static async ValueTask<AdtsReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            AdtsReaderOptions options, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            AdtsReader reader = new(source, allocator, options);
            bool success = false;
            try
            {
                Memory<byte> prefix = reader.scratch.Memory[..AdtsFrameHeader.ByteLength];
                await source.ReadExactlyAsync(prefix, cancellationToken).ConfigureAwait(false);
                if (Id3TagHeader.HasSignature(prefix.Span))
                {
                    reader.leadingTag = await AdtsMetadata.ReadTagsAsync(source, prefix, allocator, reader.metadataLimits, cancellationToken)
                        .ConfigureAwait(false);
                    reader.position = reader.leadingTag.EncodedBytes;
                    reader.metadataLimits = reader.leadingTag.RemainingLimits;
                    reader.Info = new("adts", tags: reader.leadingTag.Tags);
                }
                reader.FirstFrame = AdtsFrameHeader.Read(reader.scratch.Memory.Span);
                AdtsFrameValidation.RequireConfiguration(reader.FirstFrame, reader.FirstFrame, options.PacketFraming);
                reader.next = reader.FirstFrame;
                reader.Streams = Array.AsReadOnly(new[] { new EncodedStreamInfo(0, MediaKind.Audio, AacConfiguration.CodecId,
                    AdtsPacketFactory.GetFormat(options.PacketFraming), new TimeBase(1, reader.FirstFrame.SampleRate), reader.FirstFrame.ToAudioSpecificConfig()) });
                success = true;
                return reader;
            }
            finally { if (!success) { await reader.DisposeAsync().ConfigureAwait(false); } }
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            bool success = false;
            try
            {
                RequireActive();
                cancellationToken.ThrowIfCancellationRequested();
                if (ended) { success = true; return null; }
                if (next is null && !await ReadPrefixAsync(cancellationToken).ConfigureAwait(false))
                {
                    ended = true;
                    success = true;
                    return null;
                }
                using MediaPacketSideData? metadata = Id3TagHeader.HasSignature(scratch.Span)
                    ? await ReadTimedTagsAsync(cancellationToken).ConfigureAwait(false)
                    : null;
                AdtsFrameHeader header = next ?? AdtsFrameHeader.Read(scratch.Span);
                AdtsFrameValidation.RequireConfiguration(FirstFrame, header, framing);
                bool includeHeader = framing == AdtsPacketFraming.TransportFrame || header.HasCrc;
                int allocationBytes = header.FrameBytes - (includeHeader ? 0 : header.HeaderBytes);
                using WritableMediaBuffer writable = allocator.AllocateForOverwrite(allocationBytes);
                int prefixBytes = includeHeader ? AdtsFrameHeader.ByteLength : 0;
                scratch.Memory[..prefixBytes].CopyTo(writable.Memory);
                await source.ReadExactlyAsync(writable.Memory[prefixBytes..], cancellationToken).ConfigureAwait(false);
                MediaTimestamp timestamp = new(checked(rawDataBlocks * AdtsFrameValidation.SamplesPerFrame), Streams[0].TimeBase);
                position = checked(position + header.FrameBytes);
                MediaPacket packet = AdtsPacketFactory.Create(writable, header.HasCrc, timestamp,
                    new MediaDuration(header.RawDataBlockCount * AdtsFrameValidation.SamplesPerFrame, timestamp.TimeBase), framing, metadata);
                next = null;
                rawDataBlocks += header.RawDataBlockCount;
                success = true;
                return packet;
            }
            finally
            {
                if (!success) { faulted = true; scratch.Dispose(); }
                Volatile.Write(ref busy, 0);
            }
        }

        private async ValueTask<MediaPacketSideData> ReadTimedTagsAsync(CancellationToken token)
        {
            using MediaBufferBuilder encoded = new(allocator);
            using Id3Tag tags = await AdtsMetadata.ReadTagsAsync(source, scratch.Memory, allocator, metadataLimits,
                token, encoded, position).ConfigureAwait(false);
            position = checked(position + tags.EncodedBytes);
            metadataLimits = tags.RemainingLimits;
            using MediaBuffer data = encoded.Publish();
            return new(TimedId3.SideDataKind, data);
        }

        private async ValueTask<bool> ReadPrefixAsync(CancellationToken token)
        {
            int count = await source.ReadAsync(scratch.Memory[..AdtsFrameHeader.ByteLength], token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (count is < 0 or > AdtsFrameHeader.ByteLength)
            {
                throw new InvalidDataException("The ADTS source returned an invalid read count.");
            }
            if (count == 0) { return false; }
            await source.ReadExactlyAsync(scratch.Memory.Slice(count, AdtsFrameHeader.ByteLength - count), token).ConfigureAwait(false);
            if (AdtsMetadata.HasTrailerPrefix(scratch.Span))
            {
                IEnumerable<MediaTag> trailer = await AdtsMetadata.ReadTrailerAsync(source,
                    scratch.Memory[..AdtsFrameHeader.ByteLength], position, allocator, metadataLimits, token).ConfigureAwait(false);
                Info = new("adts", tags: AdtsMetadata.Tags(leadingTag, trailer));
                return false;
            }
            return true;
        }

        private void RequireActive()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted) { throw new InvalidOperationException("The ADTS reader has failed and must be disposed."); }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent ADTS reader operations are not supported.");
            }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                leadingTag?.Dispose();
                scratch.Dispose();
            }
            finally { Volatile.Write(ref busy, 0); }
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
