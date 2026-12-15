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
                throw new EndOfStreamException("The input ended inside an element.");
            }
        }

        public ValueTask<bool> FillAsync(int minimum, CancellationToken token) =>
            available.Length >= minimum ? ValueTask.FromResult(true) : RefillAsync(minimum, token);

        private async ValueTask<bool> RefillAsync(int minimum, CancellationToken token)
        {
            if (ended || minimum > Length - Position) { return false; }
            while (available.Length < minimum)
            {
                long growth = Math.Max(windowBytes, 2L * available.Length);
                int request = (int)Math.Max(windowBytes, Math.Min(minimum, growth));
                await ExtendAsync(request, minimum, null, 0, 0, token).ConfigureAwait(false);
                if (ended) { return false; }
            }
            return true;
        }

        /// <summary>Retain the unit until a delimiter is found, leaving the delimiter for the next read.</summary>
        public async ValueTask<int> FindEndAsync(int startOffset, int delimiterLength,
            Func<ReadOnlySpan<byte>, int> find, CancellationToken token)
        {
            int index = find(available.Span[startOffset..]);
            if (index >= 0) { return startOffset + index; }
            while (!ended && available.Length != Length - Position)
            {
                int request = (int)Math.Clamp(2L * available.Length, windowBytes, int.MaxValue);
                if (request <= available.Length)
                {
                    throw new NotSupportedException("The input exceeds the addressable buffer size.");
                }
                int overlap = Math.Min(delimiterLength - 1, available.Length - startOffset);
                int end = await ExtendAsync(request, request, find, overlap, delimiterLength, token).ConfigureAwait(false);
                if (end >= 0) { return end; }
            }
            return available.Length;
        }

        private async ValueTask<int> ExtendAsync(int request, int minimum, Func<ReadOnlySpan<byte>, int>? find,
            int overlap, int delimiterLength, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Length is long length) { request = (int)Math.Min(request, length - Position); }
            int count = available.Length;
            Memory<byte> destination = PrepareWindow(request);
            try
            {
                int boundary = -1;
                while (count < minimum && count < request)
                {
                    int read = source is IRandomAccessByteSource random
                        ? await random.ReadAtAsync(checked(Position + count), destination[count..], token).ConfigureAwait(false)
                        : await source.ReadAsync(destination[count..], token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if ((uint)read > (uint)(request - count))
                    {
                        throw new InvalidDataException("The byte source returned an invalid length.");
                    }
                    if (read == 0)
                    {
                        if (Length.HasValue) { throw new EndOfStreamException("The input ended before its declared length."); }
                        ended = true;
                        break;
                    }
                    int scan = count - overlap;
                    count += read;
                    if (find is not null)
                    {
                        int index = find(destination.Span[scan..count]);
                        if (index >= 0)
                        {
                            boundary = scan + index;
                            break;
                        }
                        overlap = Math.Min(delimiterLength - 1, count - scan);
                    }
                }
                available = destination[..count];
                start = 0;
                return boundary;
            }
            finally
            {
                if (available.IsEmpty) { ReleaseWindow(); }
            }
        }

        private Memory<byte> PrepareWindow(int request)
        {
            // Only unpublished windows are exclusive. Published slices may outlive this reader.
            if (writable is not null && writable.Memory.Length == windowBytes && request <= windowBytes)
            {
                Memory<byte> destination = writable.Memory[..request];
                available.CopyTo(destination);
                available = default;
                return destination;
            }
            if (available.IsEmpty) { ReleaseWindow(); }
            WritableMediaBuffer next = request <= windowBytes
                ? allocator.RentInputWindow(request)
                : allocator.AllocateForOverwrite(request);
            try
            {
                available.CopyTo(next.Memory);
                ReleaseWindow();
                writable = next;
                return next.Memory;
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
