// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Id3;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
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
        private readonly int maxMetadataBytes;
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
            maxMetadataBytes = options.MaxMetadataBytes;
            scratch = allocator.Allocate(AdtsFrameHeader.ByteLength + 2);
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
                    reader.leadingTag = await AdtsMetadata.ReadLeadingAsync(source, prefix, allocator, options, cancellationToken)
                        .ConfigureAwait(false);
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
                AdtsFrameHeader? header = next ?? await ReadHeaderAsync(cancellationToken).ConfigureAwait(false);
                if (header is null) { ended = true; success = true; return null; }
                AdtsFrameValidation.RequireConfiguration(FirstFrame, header.Value, framing);
                int allocationBytes = framing switch
                {
                    AdtsPacketFraming.TransportFrame => header.Value.FrameBytes,
                    AdtsPacketFraming.RawAccessUnit => header.Value.FrameBytes - header.Value.HeaderBytes
                        + (header.Value.HasCrc ? AdtsPacketProtection.PrefixByteLength : 0),
                    _ => throw new ArgumentOutOfRangeException(nameof(framing))
                };
                using WritableMediaBuffer writable = allocator.Allocate(allocationBytes);
                int prefixBytes = 0;
                if (framing == AdtsPacketFraming.TransportFrame)
                {
                    scratch.Memory[..AdtsFrameHeader.ByteLength].CopyTo(writable.Memory);
                    prefixBytes = AdtsFrameHeader.ByteLength;
                }
                else if (header.Value.HasCrc)
                {
                    scratch.Memory[..AdtsFrameHeader.ByteLength].CopyTo(writable.Memory);
                    await source.ReadExactlyAsync(writable.Memory.Slice(AdtsFrameHeader.ByteLength, 2), cancellationToken).ConfigureAwait(false);
                    prefixBytes = AdtsPacketProtection.PrefixByteLength;
                }
                await source.ReadExactlyAsync(writable.Memory[prefixBytes..], cancellationToken).ConfigureAwait(false);
                MediaTimestamp timestamp = new(checked(rawDataBlocks * AdtsFrameValidation.SamplesPerFrame), Streams[0].TimeBase);
                using MediaBuffer buffer = writable.Publish();
                MediaPacket packet = AdtsPacketFactory.Create(buffer, header.Value.HasCrc, timestamp,
                    new MediaDuration(header.Value.RawDataBlockCount * AdtsFrameValidation.SamplesPerFrame, timestamp.TimeBase), framing);
                next = null;
                rawDataBlocks += header.Value.RawDataBlockCount;
                success = true;
                return packet;
            }
            finally
            {
                if (!success) { faulted = true; scratch.Dispose(); }
                Volatile.Write(ref busy, 0);
            }
        }

        private async ValueTask<AdtsFrameHeader?> ReadHeaderAsync(CancellationToken token)
        {
            int count = await source.ReadAsync(scratch.Memory[..AdtsFrameHeader.ByteLength], token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (count is < 0 or > AdtsFrameHeader.ByteLength)
            {
                throw new InvalidDataException("The ADTS source returned an invalid read count.");
            }
            if (count == 0) { return null; }
            await source.ReadExactlyAsync(scratch.Memory.Slice(count, AdtsFrameHeader.ByteLength - count), token).ConfigureAwait(false);
            if (Id3v1Metadata.HasSignature(scratch.Memory.Span))
            {
                Id3v1Metadata trailer = await AdtsMetadata.ReadTrailerAsync(source, scratch.Memory[..AdtsFrameHeader.ByteLength],
                    allocator, maxMetadataBytes - (leadingTag?.EncodedBytes ?? 0), token).ConfigureAwait(false);
                Info = new("adts", tags: AdtsMetadata.Tags(leadingTag, trailer));
                return null;
            }
            return AdtsFrameHeader.Read(scratch.Memory.Span);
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
