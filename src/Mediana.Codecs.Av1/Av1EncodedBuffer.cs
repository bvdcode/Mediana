// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.Av1
{
    internal class Av1EncodedBuffer(MediaBufferAllocator allocator, int capacity) : IDisposable
    {
        private WritableMediaBuffer storage = allocator.Allocate(capacity);
        private int length;

        internal int Length => length;
        internal Span<byte> Span => storage.Span[..length];

        internal void WriteByte(byte value) => Reserve(1)[0] = value;
        internal void Write(ReadOnlySpan<byte> value) => value.CopyTo(Reserve(value.Length));

        internal Span<byte> Reserve(int count)
        {
            int required = checked(length + count);
            if (required > storage.Memory.Length)
            {
                WritableMediaBuffer previous = storage;
                WritableMediaBuffer next = allocator.Allocate(Math.Max(required, checked(previous.Memory.Length * 2)));
                Span.CopyTo(next.Span);
                storage = next;
                previous.Dispose();
            }
            int offset = length;
            length = required;
            return storage.Span.Slice(offset, count);
        }

        internal void PropagateCarry(int start)
        {
            Span<byte> bytes = Span;
            for (int index = bytes.Length - 1; index >= start; index--)
            {
                bytes[index]++;
                if (bytes[index] != 0) { return; }
            }
            throw new InvalidOperationException("An AV1 tile carry escaped its arithmetic interval.");
        }

        internal MediaBuffer Publish()
        {
            using MediaBuffer buffer = storage.Publish();
            return buffer.Slice(0, length);
        }

        public void Dispose()
        {
            storage.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
