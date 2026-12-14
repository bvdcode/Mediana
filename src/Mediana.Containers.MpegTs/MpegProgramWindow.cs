// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class MpegProgramWindow(IRandomAccessByteSource source, MediaBufferAllocator allocator) : IDisposable
    {
        private readonly WritableMediaBuffer buffer = allocator.Allocate(64 * 1024);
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
            int remaining = relative >= 0 && relative < length ? length - (int)relative : 0;
            if (remaining > 0)
            {
                buffer.Span.Slice((int)relative, remaining).CopyTo(buffer.Span);
            }
            length = (int)Math.Min(buffer.Memory.Length, Length - offset);
            start = offset;
            await source.ReadExactlyAtAsync(offset + remaining, buffer.Memory[remaining..length], token).ConfigureAwait(false);
            return buffer.Memory[..length];
        }

        public void Dispose()
        {
            buffer.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
