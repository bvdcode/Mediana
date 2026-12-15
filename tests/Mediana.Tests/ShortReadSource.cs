// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Tests
{
    internal class ShortReadSource(byte[] data, int maxRead = 1) : IByteSource
    {
        public int Position { get; private set; }
        public int ReadCount { get; private set; }
        public int FirstRequest { get; private set; }
        public long? Length => null;
        public bool IsDisposed { get; private set; }

        public ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (++ReadCount == 1) { FirstRequest = destination.Length; }
            if (Position == data.Length || destination.IsEmpty)
            {
                return ValueTask.FromResult(0);
            }
            int count = Math.Min(Math.Min(destination.Length, data.Length - Position), maxRead);
            data.AsMemory(Position, count).CopyTo(destination);
            Position += count;
            return ValueTask.FromResult(count);
        }

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
