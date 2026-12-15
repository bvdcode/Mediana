// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.IO
{
    /// <summary>One bounded range of read-ahead for immutable high-latency inputs. Borrows the underlying random
    /// access source, has an independent sequential cursor, and owns the allocator-backed cache. Calls must not overlap.</summary>
    public class ReadAheadByteSource : IRandomAccessByteSource
    {
        private readonly IRandomAccessByteSource source;
        private readonly WritableMediaBuffer buffer;
        private long start;
        private int available;
        private long cursor;
        private bool disposed;

        public ReadAheadByteSource(IRandomAccessByteSource source, MediaBufferAllocator allocator, int windowBytes)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowBytes);
            this.source = source;
            buffer = allocator.AllocateForOverwrite(windowBytes);
        }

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
            if (offset < start || offset - start >= available)
            {
                if (destination.Length >= buffer.Memory.Length)
                {
                    return await source.ReadAtAsync(offset, destination, cancellationToken).ConfigureAwait(false);
                }
                available = 0;
                int size = (int)Math.Min(buffer.Memory.Length, (Length ?? long.MaxValue) - offset);
                int count = await source.ReadAtAsync(offset, buffer.Memory[..size], cancellationToken).ConfigureAwait(false);
                if ((uint)count > (uint)size) { throw new InvalidDataException("The source returned an invalid range length."); }
                start = offset;
                available = count;
            }
            int position = (int)(offset - start);
            int copy = Math.Min(available - position, destination.Length);
            buffer.Memory.Slice(position, copy).CopyTo(destination);
            return copy;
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
