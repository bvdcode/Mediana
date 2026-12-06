// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Av1
{
    internal class Av1AnnexBReader(IByteSource source, MediaBufferAllocator allocator) : IContainerReader
    {
        private const int ReadSize = 16 * 1024;
        private readonly WritableMediaBuffer staging = allocator.Allocate(ReadSize);
        private MediaBuffer? openingUnit;
        private int offset;
        private int available;
        private bool ended;
        private bool disposed;
        private bool faulted;
        private int busy;

        public ContainerInfo Info { get; } = new("av1-annexb");
        public IReadOnlyList<EncodedStreamInfo> Streams { get; private set; } = [];

        internal static async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            Av1AnnexBReader reader = new(source, allocator);
            bool opened = false;
            try
            {
                reader.openingUnit = await reader.ReadUnitAsync(cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidDataException("The AV1 Annex B stream is empty.");
                ReadOnlySpan<byte> sequence = Av1AnnexBFraming.FindSequence(reader.openingUnit.Memory.Span);
                if (sequence.IsEmpty)
                {
                    throw new InvalidDataException("The opening AV1 Annex B temporal unit requires a sequence header.");
                }
                reader.Streams = Array.AsReadOnly(new[] { new EncodedStreamInfo(0, MediaKind.Video,
                    Av1CodecConfigurationRecord.CodecId, StreamFormats.Av1Elementary, new(1, 1), sequence,
                    VideoDisplayMatrix.Identity) });
                opened = true;
                return reader;
            }
            finally
            {
                if (!opened) { await reader.DisposeAsync().ConfigureAwait(false); }
            }
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faulted) { throw new InvalidOperationException("The AV1 Annex B reader has failed."); }
                cancellationToken.ThrowIfCancellationRequested();
                bool succeeded = false;
                try
                {
                    using MediaBuffer? unit = openingUnit ?? await ReadUnitAsync(cancellationToken).ConfigureAwait(false);
                    openingUnit = null;
                    MediaPacket? packet = unit is null ? null : new(0, unit);
                    succeeded = true;
                    return packet;
                }
                finally
                {
                    if (!succeeded)
                    {
                        faulted = true;
                        ReleaseBuffers();
                    }
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private async ValueTask<MediaBuffer?> ReadUnitAsync(CancellationToken cancellationToken)
        {
            if (ended) { return null; }
            int? length = await ReadLengthAsync(cancellationToken).ConfigureAwait(false);
            if (length is null)
            {
                ended = true;
                return null;
            }
            if (length.Value == 0 || length.Value > Array.MaxLength)
            {
                throw new InvalidDataException("The AV1 Annex B temporal unit length is invalid.");
            }
            using WritableMediaBuffer unit = allocator.Allocate(length.Value);
            int buffered = Math.Min(length.Value, available - offset);
            staging.Memory.Slice(offset, buffered).CopyTo(unit.Memory);
            offset += buffered;
            await source.ReadExactlyAsync(unit.Memory[buffered..], cancellationToken).ConfigureAwait(false);
            int normalizedBytes = Av1AnnexBFraming.Normalize(unit.Span, cancellationToken);
            using MediaBuffer complete = unit.Publish();
            return complete.Slice(0, normalizedBytes);
        }

        private async ValueTask<int?> ReadLengthAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                ReadOnlySpan<byte> prefix = staging.Span[offset..available];
                if (Av1AnnexBFraming.TryReadLength(ref prefix, out int length))
                {
                    offset = available - prefix.Length;
                    return length;
                }
                int remaining = available - offset;
                if (remaining >= Av1AnnexBFraming.MaximumLengthBytes)
                {
                    throw new InvalidDataException("The AV1 Annex B temporal unit length is invalid.");
                }
                staging.Span.Slice(offset, remaining).CopyTo(staging.Span);
                offset = 0;
                available = remaining;
                int count = await source.ReadAsync(staging.Memory[remaining..], cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)count > (uint)(ReadSize - remaining) || (count == 0 && remaining != 0))
                {
                    throw new InvalidDataException("The AV1 Annex B temporal unit length is truncated or invalid.");
                }
                if (count == 0) { return null; }
                available += count;
            }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                ReleaseBuffers();
                return ValueTask.CompletedTask;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private void ReleaseBuffers()
        {
            openingUnit?.Dispose();
            openingUnit = null;
            staging.Dispose();
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent AV1 Annex B reader operations are not supported.");
            }
        }
    }
}
