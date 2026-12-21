// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.IO
{
    public static class RandomAccessByteSourceExtensions
    {
        /// <summary>Reads the complete range or throws on EOF. The destination may be partially filled on failure.</summary>
        public static ValueTask ReadExactlyAtAsync(this IRandomAccessByteSource source, long offset,
            Memory<byte> destination, CancellationToken cancellationToken = default) =>
            ReadRangeAsync(source, offset, destination, requiredByFormat: false, cancellationToken);

        /// <summary>Reads bytes required by a recognized media structure. A normal EOF inside that
        /// structure indicates invalid data. Partial download boundaries and source exceptions retain
        /// their I/O semantics.</summary>
        public static ValueTask ReadRequiredAtAsync(this IRandomAccessByteSource source, long offset,
            Memory<byte> destination, CancellationToken cancellationToken = default) =>
            ReadRangeAsync(source, offset, destination, requiredByFormat: true, cancellationToken);

        private static async ValueTask ReadRangeAsync(IRandomAccessByteSource source, long offset,
            Memory<byte> destination, bool requiredByFormat, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            if (offset > long.MaxValue - destination.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(offset), "The requested range exceeds the offset limit.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            int read = 0;
            while (read < destination.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = await source.ReadAtAsync(offset + read, destination[read..], cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (count < 0 || count > destination.Length - read)
                {
                    throw new InvalidDataException("The source returned an invalid read length.");
                }
                if (count == 0)
                {
                    if (requiredByFormat && !source.IsPartial)
                    {
                        throw new InvalidDataException($"The media input ends inside a required range at offset {offset + read}.");
                    }
                    throw new EndOfStreamException("The requested byte range is truncated.");
                }
                read += count;
            }
        }
    }
}
