// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.IO
{
    internal class BufferedSnapshot(AppendableByteSource source, long length, bool partial) : IRandomAccessByteSource
    {
        private long position;
        private bool disposed;

        public long? Length => length;
        public bool IsPartial => partial;

        public ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(offset, destination.Span, cancellationToken));

        public ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            int count = Read(position, destination.Span, cancellationToken);
            position += count;
            return ValueTask.FromResult(count);
        }

        private int Read(long offset, Span<byte> destination, CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            token.ThrowIfCancellationRequested();
            if (offset >= length || destination.IsEmpty) { return 0; }
            int size = (int)Math.Min(destination.Length, length - offset);
            return source.ReadSnapshot(offset, destination[..size]);
        }

        public ValueTask DisposeAsync()
        {
            disposed = true;
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
