// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.IO
{
    /// <summary>Reads a borrowed memory region without a stream or an initial copy.
    /// Keep the region alive and unchanged until the source is disposed.</summary>
    public class ReadOnlyMemoryByteSource(ReadOnlyMemory<byte> data) : IRandomAccessByteSource
    {
        private ReadOnlyMemory<byte> bytes = data;
        private int position;
        private bool disposed;

        public long? Length { get; } = data.Length;

        public ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            int count = Copy(position, destination, cancellationToken);
            position += count;
            return ValueTask.FromResult(count);
        }

        public ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            return ValueTask.FromResult(Copy(offset, destination, cancellationToken));
        }

        private int Copy(long offset, Memory<byte> destination, CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            token.ThrowIfCancellationRequested();
            if (offset >= bytes.Length)
            {
                return 0;
            }
            int length = Math.Min(destination.Length, bytes.Length - (int)offset);
            bytes.Span.Slice((int)offset, length).CopyTo(destination.Span);
            return length;
        }

        public ValueTask DisposeAsync()
        {
            disposed = true;
            bytes = default;
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
