// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class MpegIndexByteSource(IRandomAccessByteSource source, MediaBufferAllocator allocator) : IRandomAccessByteSource
    {
        private readonly WritableMediaBuffer window = allocator.Allocate(64 * 1024);
        private long start = -1;
        private int length;

        public long? Length => source.Length;

        public async ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (destination.IsEmpty || offset >= source.Length!.Value) { return 0; }
            if (offset < start || offset - start >= length)
            {
                int count = (int)Math.Min(window.Memory.Length, source.Length.Value - offset);
                start = -1;
                length = 0;
                await source.ReadExactlyAtAsync(offset, window.Memory[..count], cancellationToken).ConfigureAwait(false);
                start = offset;
                length = count;
            }
            int relative = (int)(offset - start);
            int copy = Math.Min(length - relative, destination.Length);
            window.Memory.Slice(relative, copy).CopyTo(destination);
            return copy;
        }

        public ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("MPEG program indexing uses absolute byte ranges.");

        public ValueTask DisposeAsync()
        {
            window.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
