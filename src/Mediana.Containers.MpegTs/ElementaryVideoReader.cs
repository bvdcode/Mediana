// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class ElementaryVideoReader(IByteSource source, MediaBufferAllocator allocator,
        EncodedStreamInfo stream, ContainerInfo info, MediaBuffer opening, VideoStreamMetadata? metadata = null)
        : IContainerReader, IContainerStreamMetadataProvider
    {
        private const int FragmentSize = 16 * 1024;
        private MediaBuffer? openingBuffer = opening.Retain();
        private bool ended;
        private bool faulted;
        private bool disposed;
        private int busy;

        public ContainerInfo Info { get; } = info;
        public IReadOnlyList<EncodedStreamInfo> Streams { get; } = Array.AsReadOnly(new[] { stream });

        internal static async ValueTask<int> ReadOpeningAsync(IByteSource source, Memory<byte> opening,
            Func<ReadOnlySpan<byte>, bool> recognizes, CancellationToken cancellationToken)
        {
            int read = 0;
            while (read < opening.Length && !recognizes(opening.Span[..read]))
            {
                int count = await source.ReadAsync(opening[read..], cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)count > (uint)(opening.Length - read))
                {
                    throw new InvalidDataException("The source returned an invalid read length.");
                }
                if (count == 0)
                {
                    break;
                }
                read += count;
            }
            return read;
        }

        public StreamMetadata? GetStreamMetadata(int streamIndex)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNotEqual(streamIndex, 0);
            return metadata;
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faulted) { throw new InvalidOperationException("The elementary video reader has failed."); }
                cancellationToken.ThrowIfCancellationRequested();
                if (openingBuffer is MediaBuffer header)
                {
                    MediaPacket result = new(0, header);
                    openingBuffer = null;
                    header.Dispose();
                    succeeded = true;
                    return result;
                }
                if (ended) { succeeded = true; return null; }
                using WritableMediaBuffer writable = allocator.Allocate(FragmentSize);
                int count = await source.ReadAsync(writable.Memory, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)count > FragmentSize)
                {
                    throw new InvalidDataException("The source returned an invalid read length.");
                }
                if (count == 0) { ended = true; succeeded = true; return null; }
                using MediaBuffer retained = writable.Publish();
                using MediaBuffer payload = retained.Slice(0, count);
                MediaPacket packet = new(0, payload);
                succeeded = true;
                return packet;
            }
            finally
            {
                if (!succeeded)
                {
                    faulted = true;
                    ReleaseHeader();
                }
                Volatile.Write(ref busy, 0);
            }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                ReleaseHeader();
            }
            finally { Volatile.Write(ref busy, 0); }
            return ValueTask.CompletedTask;
        }

        private void ReleaseHeader()
        {
            openingBuffer?.Dispose();
            openingBuffer = null;
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent elementary video reader operations are not supported.");
            }
        }
    }
}
