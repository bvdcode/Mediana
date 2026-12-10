// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Id3;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana
{
    internal static class MediaInputProbe
    {
        public static ValueTask<int> ReadAsync(IByteSource source, Memory<byte> destination, CancellationToken cancellationToken) =>
            ReadAtOffsetAsync(source, destination, 0, cancellationToken);

        private static async ValueTask<int> ReadAtOffsetAsync(IByteSource source, Memory<byte> destination, long offset,
            CancellationToken cancellationToken)
        {
            int read = 0;
            while (read < destination.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = source is IRandomAccessByteSource randomSource
                    ? await randomSource.ReadAtAsync(offset + read, destination[read..], cancellationToken).ConfigureAwait(false)
                    : await source.ReadAsync(destination[read..], cancellationToken).ConfigureAwait(false);
                if (count < 0 || count > destination.Length - read)
                {
                    throw new InvalidDataException("The source returned an invalid read length.");
                }
                if (count == 0)
                {
                    break;
                }
                read += count;
            }
            cancellationToken.ThrowIfCancellationRequested();
            return read;
        }

        public static IByteSource Replay(IByteSource source, MediaBuffer prefix, int prefixLength) =>
            source is IRandomAccessByteSource randomAccess
                ? new RandomAccessCursorByteSource(randomAccess, leaveOpen: true)
                : new PrefixByteSource(source, prefix, prefixLength, leaveOpen: true);

        public static async ValueTask<(int Read, IByteSource Replay)> ReadAfterId3Async(IByteSource source,
            Memory<byte> prefix, int read, int maxProbeBytes, MediaBufferAllocator allocator, CancellationToken token)
        {
            if (maxProbeBytes < Id3TagHeader.HeaderBytes)
            {
                throw new NotSupportedException("The ID3 header exceeds the configured probe limit.");
            }
            using WritableMediaBuffer header = allocator.Allocate(Id3TagHeader.HeaderBytes);
            int headerRead = Math.Min(read, Id3TagHeader.HeaderBytes);
            prefix[..headerRead].CopyTo(header.Memory);
            headerRead += await ReadAtOffsetAsync(source, header.Memory[headerRead..], headerRead, token).ConfigureAwait(false);
            Id3TagHeader tag = Id3TagHeader.Read(header.Memory.Span[..headerRead], maxProbeBytes);
            if (prefix.Length > maxProbeBytes - tag.EncodedBytes)
            {
                throw new NotSupportedException("The signature after the ID3 tag exceeds the configured probe limit.");
            }
            if (source.Length is long sourceLength && tag.EncodedBytes > sourceLength)
            {
                throw new InvalidDataException("The ID3 tag exceeds the input length.");
            }
            if (source is IRandomAccessByteSource random)
            {
                int payloadRead = await ReadAtOffsetAsync(random, prefix, tag.EncodedBytes, token).ConfigureAwait(false);
                return (payloadRead, new RandomAccessCursorByteSource(random, leaveOpen: true));
            }

            using WritableMediaBuffer buffered = allocator.Allocate(tag.EncodedBytes + prefix.Length);
            header.Memory.CopyTo(buffered.Memory);
            prefix[..read].CopyTo(buffered.Memory);
            int consumed = Math.Max(read, Id3TagHeader.HeaderBytes);
            consumed += await ReadAsync(source, buffered.Memory[consumed..], token).ConfigureAwait(false);
            if (consumed < tag.EncodedBytes)
            {
                throw new InvalidDataException("The input ends within its ID3 tag.");
            }
            int signatureLength = consumed - tag.EncodedBytes;
            buffered.Memory.Slice(tag.EncodedBytes, signatureLength).CopyTo(prefix);
            using MediaBuffer complete = buffered.Publish();
            return (signatureLength, new PrefixByteSource(source, complete, consumed, leaveOpen: true));
        }
    }
}
