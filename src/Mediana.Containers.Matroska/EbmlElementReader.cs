// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    /// <summary>Reads bounded element headers without moving or owning the source.
    /// Operations and disposal must not overlap. Unknown extents require schema-level resolution.</summary>
    internal class EbmlElementReader : IDisposable
    {
        private const int HeaderBytes = 4 + 8;
        private readonly IRandomAccessByteSource source;
        private readonly WritableMediaBuffer storage;
        private readonly int maximumIdWidth;
        private readonly int maximumSizeWidth;
        private readonly int initialBytes;
        private long windowOffset;
        private int windowSize;
        private bool disposed;

        public EbmlElementReader(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            int maximumIdWidth = 4, int maximumSizeWidth = 8, int minimumReadBytes = 0)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfLessThan(maximumIdWidth, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumIdWidth, 4);
            ArgumentOutOfRangeException.ThrowIfLessThan(maximumSizeWidth, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumSizeWidth, 8);
            if (source.Length is < 0)
            {
                throw new ArgumentException("The byte source length cannot be negative.", nameof(source));
            }
            this.source = source;
            this.maximumIdWidth = maximumIdWidth;
            this.maximumSizeWidth = maximumSizeWidth;
            initialBytes = minimumReadBytes == 0 ? HeaderBytes : Math.Max(maximumIdWidth + 1, minimumReadBytes);
            storage = allocator.Allocate(Math.Max(HeaderBytes, initialBytes));
        }

        public async ValueTask<EbmlElement?> ReadAsync(long offset, long? parentEnd,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            cancellationToken.ThrowIfCancellationRequested();
            long? limit = parentEnd ?? source.Length;
            if (limit is long end)
            {
                if (end < offset || (source.Length is long inputEnd && end > inputEnd))
                {
                    throw new InvalidDataException("The EBML element range exceeds its parent or input.");
                }
                if (end == offset)
                {
                    return null;
                }
            }
            int available = (int)Math.Min(storage.Memory.Length, (limit ?? long.MaxValue) - offset);
            if (available == 0)
            {
                throw new InvalidDataException("The EBML header exceeds the addressable input.");
            }
            Memory<byte> header = storage.Memory[..Math.Min(initialBytes, available)];
            windowSize = 0;
            int read = 0;
            while (read < header.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = await source.ReadAtAsync(offset + read, header[read..], cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (count < 0 || count > header.Length - read)
                {
                    throw new InvalidDataException("The byte source returned an invalid EBML read length.");
                }
                if (count == 0)
                {
                    break;
                }
                read += count;
                if (read == header.Length && read < available)
                {
                    int idBytes = EbmlInteger.GetWidth(header.Span[0]);
                    if (idBytes <= maximumIdWidth)
                    {
                        int headerBytes = idBytes + EbmlInteger.GetWidth(header.Span[idBytes]);
                        if (headerBytes > read)
                        {
                            header = storage.Memory[..Math.Min(headerBytes, available)];
                        }
                    }
                }
            }
            if (read == 0)
            {
                if (limit is not null)
                {
                    throw new EndOfStreamException("The EBML element header is truncated.");
                }
                return null;
            }
            windowOffset = offset;
            windowSize = read;
            return EbmlElement.ReadHeader(header.Span[..read], offset, limit, maximumIdWidth, maximumSizeWidth);
        }

        /// <summary>Returns the buffered start of an element payload until the next header read.</summary>
        public ReadOnlyMemory<byte> GetDataPrefix(EbmlElement element)
        {
            long start = element.DataOffset - windowOffset;
            if (start < 0 || start >= windowSize)
            {
                return default;
            }
            int length = (int)Math.Min(windowSize - start, element.DataSize ?? long.MaxValue);
            return storage.Memory.Slice((int)start, length);
        }

        public void Dispose()
        {
            disposed = true;
            storage.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
