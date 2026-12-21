// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.IO
{
    /// <summary>Bounded read-ahead for immutable high-latency inputs. Borrows the underlying random
    /// access source, has an independent sequential cursor, and owns the allocator-backed cache. Calls must not overlap.</summary>
    public class ReadAheadByteSource : IRandomAccessByteSource
    {
        private readonly IRandomAccessByteSource source;
        private readonly WritableMediaBuffer buffer;
        private readonly int windowBytes;
        private readonly (long Start, int Length)[] ranges;
        private long cursor;
        private bool disposed;

        public ReadAheadByteSource(IRandomAccessByteSource source, MediaBufferAllocator allocator, int windowBytes)
            : this(source, allocator, windowBytes, 1)
        {
        }

        /// <summary>Keep multiple ranges for interleaved packet reads and repeated access after indexing.
        /// The payload budget is windowBytes times windowCount, subject to allocator rounding.</summary>
        public ReadAheadByteSource(IRandomAccessByteSource source, MediaBufferAllocator allocator, int windowBytes, int windowCount)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowCount);
            int capacity = checked(windowBytes * windowCount);
            this.source = source;
            this.windowBytes = windowBytes;
            buffer = allocator.AllocateForOverwrite(capacity);
            try
            {
                ranges = new (long, int)[windowCount];
            }
            finally
            {
                if (ranges is null) { buffer.Dispose(); }
            }
        }

        int IRandomAccessByteSource.ReadAheadBytes => windowBytes;

        ValueTask IRandomAccessByteSource.ReadSparseRangeAsync(long offset, Memory<byte> destination, CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            int slot = (int)(offset / windowBytes % ranges.Length);
            (long start, int available) = ranges[slot];
            if (offset >= start && offset - start <= available - destination.Length)
            {
                token.ThrowIfCancellationRequested();
                buffer.Memory.Slice(slot * windowBytes + (int)(offset - start), destination.Length).CopyTo(destination);
                return ValueTask.CompletedTask;
            }
            return source.ReadRequiredAtAsync(offset, destination, token);
        }

        public bool IsPartial => source.IsPartial;
        public long? Length => source.Length;

        public async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            int count = await ReadAtAsync(cursor, destination, cancellationToken).ConfigureAwait(false);
            cursor = checked(cursor + count);
            return count;
        }

        public async ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            cancellationToken.ThrowIfCancellationRequested();
            if (destination.IsEmpty || offset >= Length) { return 0; }
            long page = offset / windowBytes;
            int slot = ranges.Length == 1 ? 0 : (int)(page % ranges.Length);
            (long start, int available) = ranges[slot];
            if (offset < start || offset - start >= available)
            {
                if (destination.Length >= windowBytes)
                {
                    return await source.ReadAtAsync(offset, destination, cancellationToken).ConfigureAwait(false);
                }
                long aligned = page * windowBytes;
                bool partialPage = available > 0 && start >= aligned && start - aligned < windowBytes;
                start = ranges.Length == 1 || partialPage ? offset : aligned;
                available = await FillAsync(slot, start, cancellationToken).ConfigureAwait(false);
                if (available == 0) { return 0; }
                if (offset - start >= available)
                {
                    start = offset;
                    available = await FillAsync(slot, start, cancellationToken).ConfigureAwait(false);
                }
            }
            int position = (int)(offset - start);
            int copy = Math.Min(available - position, destination.Length);
            buffer.Memory.Slice(slot * windowBytes + position, copy).CopyTo(destination);
            return copy;
        }

        private async ValueTask<int> FillAsync(int slot, long start, CancellationToken cancellationToken)
        {
            ranges[slot] = default;
            int size = (int)Math.Min(windowBytes, (Length ?? long.MaxValue) - start);
            Memory<byte> range = buffer.Memory.Slice(slot * windowBytes, size);
            int count = await source.ReadAtAsync(start, range, cancellationToken).ConfigureAwait(false);
            if ((uint)count > (uint)size) { throw new InvalidDataException("The source returned an invalid range length."); }
            ranges[slot] = (start, count);
            return count;
        }

        public ValueTask DisposeAsync()
        {
            disposed = true;
            buffer.Dispose();
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
