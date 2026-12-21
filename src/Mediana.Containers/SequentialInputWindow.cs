// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers
{
    /// <summary>Forward cursor over borrowed input. Packets can retain slices across refills.
    /// Nested parsers can address the current window by its original file offsets.</summary>
    internal class SequentialInputWindow(IByteSource source, MediaBufferAllocator allocator) : IRandomAccessByteSource
    {
        internal const int DefaultWindowBytes = 32 * 1024;
        private readonly int windowBytes = allocator.HasExplicitLimit ? 4096 : DefaultWindowBytes;

        internal static WritableMediaBuffer AllocateProbe(MediaBufferAllocator allocator, int required, int preferred) =>
            preferred > required && !allocator.HasExplicitLimit && allocator.CanPreallocate(preferred)
                ? allocator.RentInputWindow(preferred)
                : allocator.Allocate(required);

        private WritableMediaBuffer? writable;
        private MediaBuffer? published;
        private ReadOnlyMemory<byte> available;
        private int start;
        private bool ended;

        public long? Length { get; } = source.Length;
        public long Position { get; private set; }
        public ReadOnlyMemory<byte> Available => available;
        public MediaBuffer Buffer
        {
            get
            {
                if (published is not null) { return published; }
                if (writable is null) { throw new InvalidOperationException("The input window is empty."); }
                published = writable.Publish(start + available.Length);
                writable = null;
                return published;
            }
        }
        public int Start => start;

        public void Advance(int count)
        {
            available = available[count..];
            start += count;
            Position = checked(Position + count);
        }

        public async ValueTask SkipAsync(long count, CancellationToken token)
        {
            while (count > 0)
            {
                token.ThrowIfCancellationRequested();
                if (available.IsEmpty)
                {
                    await RequireAsync(1, token).ConfigureAwait(false);
                }
                int step = (int)Math.Min(count, available.Length);
                Advance(step);
                count -= step;
            }
        }

        public async ValueTask RequireAsync(long count, CancellationToken token)
        {
            if (count > int.MaxValue)
            {
                throw new NotSupportedException("A sequential input element exceeds the addressable buffer size.");
            }
            if (count > available.Length && !await FillAsync((int)count, token).ConfigureAwait(false))
            {
                throw new InvalidDataException("The input ended inside an element.");
            }
        }

        public ValueTask<bool> FillAsync(int minimum, CancellationToken token) =>
            available.Length >= minimum ? ValueTask.FromResult(true) : RefillAsync(minimum, token);

        private async ValueTask<bool> RefillAsync(int minimum, CancellationToken token)
        {
            if (ended || minimum > Length - Position) { return false; }
            try
            {
                token.ThrowIfCancellationRequested();
                while (available.Length < minimum)
                {
                    int count = available.Length;
                    int request = (int)Math.Max(windowBytes, Math.Min(minimum, 2L * count));
                    Memory<byte> destination = PrepareWindow(request);
                    do
                    {
                        int read = await ReadMoreAsync(destination, count, token).ConfigureAwait(false);
                        ValidateRead(read, destination.Length - count, token);
                        count += read;
                    }
                    while (!ended && count < minimum && count < destination.Length);
                    SetAvailable(destination, count);
                    if (ended) { return false; }
                }
                return true;
            }
            finally
            {
                if (available.IsEmpty) { ReleaseWindow(); }
            }
        }

        /// <summary>Retain the unit until a delimiter is found, leaving the delimiter for the next read.</summary>
        public async ValueTask<int> FindEndAsync(int startOffset, int delimiterLength,
            Func<ReadOnlySpan<byte>, int> find, CancellationToken token)
        {
            int index = find(available.Span[startOffset..]);
            if (index >= 0) { return startOffset + index; }
            try
            {
                while (!ended && available.Length != Length - Position)
                {
                    token.ThrowIfCancellationRequested();
                    int count = available.Length;
                    int request = (int)Math.Clamp(2L * count, windowBytes, int.MaxValue);
                    if (request <= count)
                    {
                        throw new NotSupportedException("The input exceeds the addressable buffer size.");
                    }
                    Memory<byte> destination = PrepareWindow(request);
                    do
                    {
                        int read = await ReadMoreAsync(destination, count, token).ConfigureAwait(false);
                        ValidateRead(read, destination.Length - count, token);
                        if (ended) { break; }
                        int scan = Math.Max(startOffset, count - (delimiterLength - 1));
                        count += read;
                        index = find(destination.Span[scan..count]);
                        if (index >= 0)
                        {
                            SetAvailable(destination, count);
                            return scan + index;
                        }
                    }
                    while (count < destination.Length);
                    SetAvailable(destination, count);
                }
                return available.Length;
            }
            finally
            {
                if (available.IsEmpty) { ReleaseWindow(); }
            }
        }

        private ValueTask<int> ReadMoreAsync(Memory<byte> destination, int count, CancellationToken token) =>
            source is IRandomAccessByteSource random
                ? random.ReadAtAsync(checked(Position + count), destination[count..], token)
                : source.ReadAsync(destination[count..], token);

        private void ValidateRead(int read, int capacity, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if ((uint)read > (uint)capacity)
            {
                throw new InvalidDataException("The byte source returned an invalid length.");
            }
            if (read == 0)
            {
                if (Length.HasValue) { throw new InvalidDataException("The input ended before its declared length."); }
                ended = true;
            }
        }

        private void SetAvailable(Memory<byte> destination, int count)
        {
            available = destination[..count];
            start = 0;
        }

        private Memory<byte> PrepareWindow(int request)
        {
            if (Length is long length) { request = (int)Math.Min(request, length - Position); }
            // Only unpublished windows are exclusive. Published slices may outlive this reader.
            if (request <= windowBytes && writable is not null)
            {
                Memory<byte> memory = writable.Memory;
                if (memory.Length == windowBytes)
                {
                    if (!available.IsEmpty) { available.CopyTo(memory); }
                    available = default;
                    return memory[..request];
                }
            }
            if (available.IsEmpty) { ReleaseWindow(); }
            WritableMediaBuffer next = request <= windowBytes
                ? allocator.RentInputWindow(request)
                : allocator.AllocateForOverwrite(request);
            try
            {
                Memory<byte> destination = next.Memory;
                if (!available.IsEmpty)
                {
                    available.CopyTo(destination);
                    ReleaseWindow();
                }
                writable = next;
                return destination;
            }
            finally
            {
                if (writable != next) { next.Dispose(); }
            }
        }

        private void ReleaseWindow()
        {
            available = default;
            published?.Dispose();
            published = null;
            writable?.Dispose();
            writable = null;
        }

        public ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long relative = offset - Position;
            if ((ulong)relative > (ulong)available.Length)
            {
                throw new InvalidOperationException("The requested bytes are outside the current input window.");
            }
            ReadOnlyMemory<byte> data = available[(int)relative..];
            int count = Math.Min(data.Length, destination.Length);
            data[..count].CopyTo(destination);
            return ValueTask.FromResult(count);
        }

        public async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            if (destination.IsEmpty || (available.IsEmpty && !await FillAsync(1, cancellationToken).ConfigureAwait(false)))
            {
                return 0;
            }
            int count = Math.Min(available.Length, destination.Length);
            available[..count].CopyTo(destination);
            Advance(count);
            return count;
        }

        public ValueTask DisposeAsync()
        {
            ReleaseWindow();
            ended = true;
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
