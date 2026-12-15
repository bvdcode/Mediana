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
        private readonly int windowBytes = allocator.HasExplicitLimit ? 4096 : 32768;
        private MediaBuffer? buffer;
        private ReadOnlyMemory<byte> available;
        private int start;
        private bool ended;

        public long? Length => source.Length;
        public long Position { get; private set; }
        public ReadOnlyMemory<byte> Available => available;
        public MediaBuffer Buffer => buffer ?? throw new InvalidOperationException("The input window is empty.");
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

        public async ValueTask<bool> FillAsync(int minimum, CancellationToken token)
        {
            if (available.Length >= minimum) { return true; }
            if (ended)
            {
                return false;
            }
            int count = available.Length;
            while (count < minimum)
            {
                token.ThrowIfCancellationRequested();
                long growth = Math.Max(windowBytes, 2L * count);
                int request = (int)Math.Max(windowBytes, Math.Min(minimum, growth));
                if (Length is long length)
                {
                    if (minimum > length - Position)
                    {
                        return false;
                    }
                    request = (int)Math.Min(request, length - Position);
                }
                if (count == 0)
                {
                    buffer?.Dispose();
                    buffer = null;
                    available = default;
                }
                using WritableMediaBuffer writable = allocator.AllocateForOverwrite(request);
                available.CopyTo(writable.Memory);
                buffer?.Dispose();
                buffer = null;
                available = default;
                do
                {
                    int read = source is IRandomAccessByteSource random
                        ? await random.ReadAtAsync(checked(Position + count), writable.Memory[count..], token).ConfigureAwait(false)
                        : await source.ReadAsync(writable.Memory[count..], token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if ((uint)read > (uint)(request - count))
                    {
                        throw new InvalidDataException("The byte source returned an invalid length.");
                    }
                    if (read == 0)
                    {
                        ended = true;
                        return false;
                    }
                    count += read;
                }
                while (count < minimum && count < request);
                buffer = writable.Publish(count);
                available = buffer.Memory;
                start = 0;
            }
            return true;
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
            buffer?.Dispose();
            buffer = null;
            available = default;
            ended = true;
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
