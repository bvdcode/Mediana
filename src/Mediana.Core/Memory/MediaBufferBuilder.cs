// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Core.Memory
{
    internal class MediaBufferBuilder(MediaBufferAllocator allocator) : IDisposable
    {
        private WritableMediaBuffer? storage;
        private bool disposed;

        internal int Length { get; private set; }
        internal ReadOnlyMemory<byte> Memory => storage is null ? default : storage.Memory[..Length];
        internal Span<byte> Written => storage is null ? default : storage.Span[..Length];

        internal void Clear()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Length = 0;
        }

        internal Span<byte> Append(int bytes, int initialCapacity)
        {
            Span<byte> available = GetAppendSpan(bytes, initialCapacity);
            Length += bytes;
            return available[..bytes];
        }

        internal Span<byte> GetAppendSpan(int minimumBytes, int initialCapacity)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(minimumBytes);
            int end = checked(Length + minimumBytes);
            if (storage is null || end > storage.Memory.Length)
            {
                int capacity = (int)Math.Min(int.MaxValue, Math.Max(end,
                    storage is null ? initialCapacity : (long)storage.Memory.Length * 2));
                WritableMediaBuffer? previous = storage;
                WritableMediaBuffer next = allocator.Allocate(capacity);
                bool transferred = false;
                try
                {
                    Memory.Span.CopyTo(next.Span);
                    storage = next;
                    transferred = true;
                }
                finally
                {
                    if (!transferred) { next.Dispose(); }
                }
                previous?.Dispose();
            }
            return storage.Span[Length..];
        }

        internal void Advance(int bytes)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(bytes);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes, (storage?.Memory.Length ?? 0) - Length);
            Length += bytes;
        }

        internal MediaBuffer Publish()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            using MediaBuffer full = (storage ?? throw new InvalidOperationException("The media buffer is empty.")).Publish();
            storage = null;
            MediaBuffer result = full.Slice(0, Length);
            Length = 0;
            return result;
        }

        public void Dispose()
        {
            if (disposed) { return; }
            disposed = true;
            WritableMediaBuffer? previous = storage;
            storage = null;
            Length = 0;
            previous?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
