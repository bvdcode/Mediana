// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class MpegProgramWindow(IRandomAccessByteSource source, MediaBufferAllocator allocator, int capacity = 64 * 1024, bool retainPrevious = false) : IDisposable
    {
        private readonly WritableMediaBuffer buffer = allocator.Allocate(retainPrevious ? 2 * capacity : capacity);
        private long start;
        private int length;

        public long Length { get; } = source.Length!.Value;

        // The view is valid until the next read. Preserve any partial header when sliding the window.
        public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(long offset, int minimum, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            long relative = offset - start;
            if (relative >= 0 && relative <= length - minimum)
            {
                return buffer.Memory.Slice((int)relative, length - (int)relative);
            }
            if (minimum < 1 || minimum > capacity || offset < 0 || offset > Length - minimum)
            {
                if (source.IsPartial) { throw new EndOfStreamException("The MPEG read exceeds the available input."); }
                throw new InvalidDataException("The MPEG structure extends beyond the input.");
            }
            // A PES ending in the next window may still reference the preceding transport packets.
            int history = retainPrevious && relative >= 0 && relative <= length ? (int)Math.Min(relative, capacity) : 0;
            int remaining = relative >= 0 && relative < length ? length - (int)relative : 0;
            int saved = history + remaining;
            if (saved != 0)
            {
                buffer.Span.Slice((int)relative - history, saved).CopyTo(buffer.Span);
            }
            int available = (int)Math.Min(capacity, Length - offset);
            start = offset - history;
            length = saved;
            await source.ReadRequiredAtAsync(offset + remaining, buffer.Memory.Slice(saved, available - remaining), token).ConfigureAwait(false);
            length = history + available;
            return buffer.Memory.Slice(history, available);
        }

        public async ValueTask CopyAsync(long offset, Memory<byte> destination, CancellationToken token)
        {
            while (!destination.IsEmpty)
            {
                ReadOnlyMemory<byte> data = await ReadAsync(offset, 1, token).ConfigureAwait(false);
                int count = Math.Min(destination.Length, data.Length);
                data[..count].CopyTo(destination);
                destination = destination[count..];
                offset += count;
            }
        }

        public void Dispose()
        {
            buffer.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
