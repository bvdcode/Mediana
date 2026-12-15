// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtp
{
    internal class RtpPayloadAssembly(MediaBufferAllocator allocator) : IDisposable
    {
        private WritableMediaBuffer? storage;
        public int Length { get; private set; }
        public Span<byte> Data => storage is null ? [] : storage.Span[..Length];

        public void Append(ReadOnlySpan<byte> payload)
        {
            if (!payload.IsEmpty)
            {
                payload.CopyTo(Reserve(payload.Length));
            }
        }

        public Span<byte> Reserve(int bytes, int sizeHint = 0)
        {
            int required = checked(Length + bytes);
            int capacity = storage?.Memory.Length ?? 0;
            if (required > capacity)
            {
                int nextSize = (int)Math.Min(Array.MaxLength, Math.Max(required, Math.Max(1024, (long)capacity * 2)));
                if (nextSize < required)
                {
                    throw new InvalidDataException("The RTP media unit exceeds contiguous buffer capacity.");
                }
                if (sizeHint > nextSize && allocator.CanPreallocate(sizeHint))
                {
                    nextSize = sizeHint;
                }
                WritableMediaBuffer next = allocator.Allocate(nextSize);
                if (storage is not null)
                {
                    storage.Span[..Length].CopyTo(next.Span);
                    storage.Dispose();
                }
                storage = next;
            }
            Span<byte> span = storage!.Span.Slice(Length, bytes);
            Length = required;
            return span;
        }

        public WritableMediaBuffer Detach()
        {
            if (storage is null || Length == 0)
            {
                throw new InvalidOperationException("An empty RTP media unit cannot be published.");
            }
            WritableMediaBuffer result = storage;
            storage = null;
            Length = 0;
            return result;
        }

        public void Truncate(int length)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(length, Length);
            Length = length;
        }

        public void Clear() => Length = 0;

        public void Dispose()
        {
            storage?.Dispose();
            storage = null;
            Clear();
            GC.SuppressFinalize(this);
        }
    }
}
