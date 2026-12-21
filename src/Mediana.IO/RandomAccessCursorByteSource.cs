// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.IO
{
    /// <summary>Provides an independent sequential cursor over the origin of a random access source.
    /// Range reads preserve both cursors. Operations and disposal must not overlap.</summary>
    public class RandomAccessCursorByteSource : IRandomAccessByteSource
    {
        private readonly IRandomAccessByteSource source;
        private readonly bool leaveOpen;
        private readonly long? openingLength;
        private long position;
        private bool disposed;

        public RandomAccessCursorByteSource(IRandomAccessByteSource source, bool leaveOpen = false)
            : this(source, 0, leaveOpen)
        {
        }

        /// <summary>Starts the sequential cursor at the given source-relative offset. Range reads still use the source origin.</summary>
        public RandomAccessCursorByteSource(IRandomAccessByteSource source, long offset, bool leaveOpen = false)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            openingLength = source.Length;
            if (openingLength is long length)
            {
                ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, length);
            }
            this.source = source;
            this.leaveOpen = leaveOpen;
            position = offset;
        }

        /// <summary>Keep the length reported at open, including an unknown length, across all passes.
        /// By default the cursor reports the source's current length.</summary>
        public bool PreserveOpeningLength { get; init; }

        int IRandomAccessByteSource.ReadAheadBytes => source.ReadAheadBytes;

        ValueTask IRandomAccessByteSource.ReadSparseRangeAsync(long offset, Memory<byte> destination, CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return source.ReadSparseRangeAsync(offset, destination, token);
        }

        public bool IsPartial => source.IsPartial;
        public long? Length => PreserveOpeningLength ? openingLength : source.Length;

        /// <summary>Returns this cursor to the source origin without changing the source cursor.</summary>
        public void Rewind()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            position = 0;
        }

        public async ValueTask<int> ReadAsync(Memory<byte> destination,
            CancellationToken cancellationToken = default)
        {
            int count = await ReadAtAsync(position, destination, cancellationToken).ConfigureAwait(false);
            position += count;
            return count;
        }

        public async ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            if (offset > long.MaxValue - destination.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(offset), "The requested range exceeds the offset limit.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            int count = await source.ReadAtAsync(offset, destination, cancellationToken).ConfigureAwait(false);
            if (count < 0 || count > destination.Length)
            {
                throw new InvalidDataException("The source returned an invalid read length.");
            }
            return count;
        }

        public async ValueTask DisposeAsync()
        {
            if (!disposed)
            {
                disposed = true;
                if (!leaveOpen)
                {
                    await source.DisposeAsync().ConfigureAwait(false);
                }
            }
            GC.SuppressFinalize(this);
        }
    }
}
