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
    internal abstract class Av1ElementaryReader(IByteSource source, MediaBufferAllocator allocator, string formatId)
        : IContainerReader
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

        public ContainerInfo Info { get; } = new(formatId);
        public IReadOnlyList<EncodedStreamInfo> Streams { get; private set; } = [];
        protected MediaBufferAllocator Allocator { get; } = allocator;
        protected ReadOnlySpan<byte> Prefix => staging.Span[offset..available];

        internal async ValueTask<IContainerReader> OpenAsync(CancellationToken cancellationToken)
        {
            bool opened = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                openingUnit = await ReadUnitAsync(cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidDataException("The AV1 elementary stream is empty.");
                ReadOnlySpan<byte> sequence = FindSequence(openingUnit.Memory.Span);
                if (sequence.IsEmpty)
                {
                    throw new InvalidDataException("The opening AV1 temporal unit requires a sequence header.");
                }
                Streams = Array.AsReadOnly(new[] { new EncodedStreamInfo(0, MediaKind.Video,
                    Av1CodecConfigurationRecord.CodecId, StreamFormats.Av1Elementary, new(1, 1), sequence,
                    VideoDisplayMatrix.Identity) });
                opened = true;
                return this;
            }
            finally
            {
                if (!opened) { await DisposeAsync().ConfigureAwait(false); }
            }
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faulted) { throw new InvalidOperationException("The AV1 elementary reader has failed."); }
                cancellationToken.ThrowIfCancellationRequested();
                if (ended) { return null; }
                bool succeeded = false;
                try
                {
                    using MediaBuffer? unit = openingUnit ?? await ReadUnitAsync(cancellationToken).ConfigureAwait(false);
                    openingUnit = null;
                    ended = unit is null;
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

        protected abstract ValueTask<MediaBuffer?> ReadUnitAsync(CancellationToken cancellationToken);

        protected virtual void ReleasePendingUnits()
        {
        }

        protected void Advance(int bytes) => offset += bytes;

        protected async ValueTask<bool> RefillAsync(CancellationToken cancellationToken)
        {
            int remaining = available - offset;
            staging.Span.Slice(offset, remaining).CopyTo(staging.Span);
            offset = 0;
            available = remaining;
            int count = await source.ReadAsync(staging.Memory[remaining..], cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if ((uint)count > (uint)(ReadSize - remaining))
            {
                throw new InvalidDataException("The AV1 byte source returned an invalid read length.");
            }
            available += count;
            return count != 0;
        }

        protected ValueTask CopyAsync(Memory<byte> destination, CancellationToken cancellationToken)
        {
            int buffered = Math.Min(destination.Length, available - offset);
            staging.Memory.Slice(offset, buffered).CopyTo(destination);
            offset += buffered;
            return source.ReadExactlyAsync(destination[buffered..], cancellationToken);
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
            MediaBuffer? unit = openingUnit;
            openingUnit = null;
            try { unit?.Dispose(); }
            finally
            {
                try { ReleasePendingUnits(); }
                finally { staging.Dispose(); }
            }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent AV1 elementary reader operations are not supported.");
            }
        }

        private static ReadOnlySpan<byte> FindSequence(ReadOnlySpan<byte> temporalUnit)
        {
            Av1ObuReader reader = new(temporalUnit);
            while (reader.TryRead(out int type, out ReadOnlySpan<byte> payload))
            {
                if (type == 1 && !payload.IsEmpty) { return payload; }
                if (type is 3 or 6) { break; }
            }
            return [];
        }
    }
}
