// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana
{
    /// <summary>Owns container state and any available index, and borrows the source.
    /// Sequential packet reads move forward. Indexed operations preserve the sequential cursor.
    /// Returned packets retain their storage until disposed, including after session disposal.</summary>
    public partial class ContainerSession : IContainerReader
    {
        private readonly IByteSource? replay;
        private readonly IContainerReaderFactory? rewindFactory;
        private IContainerReader? reader;
        internal MediaOpenOptions Options { get; }
        private long packetReads;
        private bool packetsStarted;
        private bool disposed;
        private bool faulted;
        private int busy;

        internal ContainerSession(IContainerReader reader, IByteSource? replay, MediaBufferAllocator allocator,
            MediaOpenOptions options, IContainerReaderFactory? rewindFactory = null)
        {
            this.reader = reader;
            this.rewindFactory = rewindFactory;
            this.replay = replay;
            Allocator = allocator;
            Options = options;
        }

        internal IndexedVideoIntervals VideoIntervals { get; } = new();
        internal IContainerReader Reader => reader ?? throw new InvalidOperationException("The container reader is unavailable.");
        internal MediaBufferAllocator Allocator { get; }
        public ContainerInfo Info => Reader.Info;
        public IReadOnlyList<EncodedStreamInfo> Streams => Reader.Streams;
        public long AllocatedBufferBytes => Allocator.AllocatedBytes;
        internal T Transfer<T>(Func<ContainerSession, T> create)
        {
            Enter();
            try
            {
                RequireActive();
                if (packetsStarted)
                {
                    throw new InvalidOperationException("Decode-session transfer requires a container whose packets have not been read.");
                }
                VideoIntervals.Clear();
                ContainerSession owner = new(Reader, replay, Allocator, Options, rewindFactory);
                T result = create(owner);
                disposed = true;
                return result;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private async ValueTask<T> ReadDataAsync<T>(int dataIndex, int? count,
            Func<int, CancellationToken, ValueTask<T>>? read, string capability, CancellationToken token)
        {
            Enter();
            bool started = false;
            bool succeeded = false;
            try
            {
                RequireActive();
                if (read is null || count is null)
                {
                    throw new NotSupportedException($"The container reader does not expose {capability}.");
                }
                ArgumentOutOfRangeException.ThrowIfNegative(dataIndex);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(dataIndex, count.Value);
                started = true;
                token.ThrowIfCancellationRequested();
                T data = await read(dataIndex, token).ConfigureAwait(false);
                succeeded = true;
                return data;
            }
            finally
            {
                if (started && !succeeded)
                {
                    faulted = true;
                }
                Volatile.Write(ref busy, 0);
            }
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                RequireActive();
                cancellationToken.ThrowIfCancellationRequested();
                CountPacketRead();
                packetsStarted = true;
                MediaPacket? packet = await Reader.ReadPacketAsync(cancellationToken).ConfigureAwait(false);
                succeeded = true;
                return packet;
            }
            finally
            {
                if (!succeeded)
                {
                    faulted = true;
                }
                Volatile.Write(ref busy, 0);
            }
        }

        public async ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    try
                    {
                        try { VideoIntervals.Clear(); }
                        finally
                        {
                            if (reader is not null) { await reader.DisposeAsync().ConfigureAwait(false); }
                        }
                    }
                    finally
                    {
                        if (replay is not null) { await replay.DisposeAsync().ConfigureAwait(false); }
                    }
                }
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
            GC.SuppressFinalize(this);
        }

        private void RequireActive()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("The container session has failed and must be disposed.");
            }
        }

        private void CountPacketRead()
        {
            if (Options.MaxPacketReads is long limit)
            {
                if (packetReads == limit)
                {
                    throw new InvalidOperationException($"The configured session limit of {limit} packet reads has been reached.");
                }
                packetReads++;
            }
        }

        internal void ValidateActive()
        {
            Enter();
            try
            {
                RequireActive();
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        internal async Task<T> UseIndexedReaderAsync<T>(Func<IIndexedContainerReader, Task<T>> operation)
        {
            Enter();
            try
            {
                RequireActive();
                if (Reader is not IIndexedContainerReader indexed)
                {
                    throw new NotSupportedException("Independent track processing requires an indexed container reader.");
                }
                return await operation(indexed).ConfigureAwait(false);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent container session operations are not supported.");
            }
        }
    }
}
