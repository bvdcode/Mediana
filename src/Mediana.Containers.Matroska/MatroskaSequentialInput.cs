// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    /// <summary>Forward-only cursor. Nested EBML parsers can address the current buffered element
    /// by its original file offsets. Outstanding packets retain immutable slices of old windows.</summary>
    internal class MatroskaSequentialInput(IByteSource source, MediaBufferAllocator allocator) : IRandomAccessByteSource
    {
        private const int HeaderBytes = 4 + 8;
        private readonly int windowBytes = allocator.HasExplicitLimit ? 4096 : 32768;
        private MediaBuffer? buffer;
        private ReadOnlyMemory<byte> available;
        private int start;
        private bool ended;

        public long? Length => source.Length;
        public long Position { get; private set; }
        public int MaximumSizeWidth { get; set; } = 8;
        public ReadOnlyMemory<byte> Available => available;
        public MediaBuffer Buffer => buffer ?? throw new InvalidOperationException("The Matroska input window is empty.");
        public int Start => start;

        /// <summary>Borrowed until the next cursor advance or refill.</summary>
        public ReadOnlyMemory<byte> GetPayload(EbmlElement element) =>
            GetRange(element.DataOffset, element.EndOffset!.Value);

        public ReadOnlyMemory<byte> GetRange(long offset, long end) =>
            available.Slice(checked((int)(offset - Position)), checked((int)(end - offset)));

        public EbmlElement? ReadChild(long offset, long end) => offset == end ? null :
            EbmlElement.ReadHeader(available.Span[checked((int)(offset - Position))..], offset, end, maximumSizeWidth: MaximumSizeWidth);

        public bool TryPeekHeader(long? boundary, out EbmlElement element)
        {
            if (available.Length >= HeaderBytes)
            {
                element = EbmlElement.ReadHeader(available.Span, Position, boundary, maximumSizeWidth: MaximumSizeWidth);
                return true;
            }
            element = default;
            return false;
        }

        public async ValueTask<EbmlElement?> PeekHeaderAsync(long? boundary, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Position == boundary)
            {
                return null;
            }
            if (TryPeekHeader(boundary, out EbmlElement element))
            {
                return element;
            }
            if (available.IsEmpty && !await FillAsync(1, token).ConfigureAwait(false))
            {
                if (boundary is not null)
                {
                    throw new EndOfStreamException("The input ends inside a Matroska element.");
                }
                return null;
            }
            int idWidth = EbmlInteger.GetWidth(available.Span[0]);
            if (idWidth > 4 || idWidth >= boundary - Position)
            {
                throw new InvalidDataException("The EBML element ID is invalid or exceeds its parent.");
            }
            await RequireAsync(idWidth + 1, token).ConfigureAwait(false);
            int sizeWidth = EbmlInteger.GetWidth(available.Span[idWidth]);
            if (sizeWidth > MaximumSizeWidth || idWidth + sizeWidth > boundary - Position)
            {
                throw new InvalidDataException("The EBML element size is invalid or exceeds its parent.");
            }
            await RequireAsync(idWidth + sizeWidth, token).ConfigureAwait(false);
            return EbmlElement.ReadHeader(available.Span, Position, boundary, maximumSizeWidth: MaximumSizeWidth);
        }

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
                throw new NotSupportedException("A sequential Matroska element exceeds the addressable buffer size.");
            }
            if (count > available.Length && !await FillAsync((int)count, token).ConfigureAwait(false))
            {
                throw new EndOfStreamException("The Matroska input ended inside an element.");
            }
        }

        private async ValueTask<bool> FillAsync(int minimum, CancellationToken token)
        {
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
                        throw new InvalidDataException("The Matroska byte source returned an invalid length.");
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
                throw new InvalidOperationException("The requested bytes are outside the current Matroska element.");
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
