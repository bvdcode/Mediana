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

        public static ValueTask<int> ReadPrefixAsync(IByteSource source, Memory<byte> destination, int required, CancellationToken token) =>
            ReadAtOffsetAsync(source, destination, 0, token, required);

        private static async ValueTask<int> ReadAtOffsetAsync(IByteSource source, Memory<byte> destination, long offset,
            CancellationToken cancellationToken, int? minimum = null)
        {
            int read = 0;
            int required = minimum ?? destination.Length;
            while (read < required)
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

        private static RandomAccessCursorByteSource ReplayCursor(IRandomAccessByteSource source) =>
            new(source, leaveOpen: true) { PreserveOpeningLength = true };

        public static IByteSource Replay(IByteSource source, MediaBuffer prefix, int prefixLength) =>
            source is IRandomAccessByteSource randomAccess
                ? ReplayCursor(randomAccess)
                : new PrefixByteSource(source, prefix, prefixLength, leaveOpen: true);

        public static async ValueTask<(int Read, IByteSource Replay)> ReadAfterId3Async(IByteSource source,
            Memory<byte> prefix, int read, int maxProbeBytes, MediaBufferAllocator allocator, CancellationToken token)
        {
            if (source is IRandomAccessByteSource random)
            {
                return await ReadAfterId3RandomAsync(random, prefix, read, maxProbeBytes, allocator, token).ConfigureAwait(false);
            }
            return await ReadAfterId3SequentialAsync(source, prefix, read, maxProbeBytes, allocator, token).ConfigureAwait(false);
        }

        private static async ValueTask<(int Read, IByteSource Replay)> ReadAfterId3RandomAsync(
            IRandomAccessByteSource source, Memory<byte> prefix, int read, int maxProbeBytes,
            MediaBufferAllocator allocator, CancellationToken token)
        {
            using WritableMediaBuffer header = allocator.Allocate(Id3TagHeader.HeaderBytes);
            int offset = 0;
            do
            {
                (Id3TagHeader tag, _) = await ReadId3TagAsync(source, prefix, read, header.Memory, offset,
                    maxProbeBytes, token).ConfigureAwait(false);
                int end = ValidateId3End(source, prefix.Length, offset, tag, maxProbeBytes);
                read = await ReadAtOffsetAsync(source, prefix, end, token).ConfigureAwait(false);
                offset = end;
            }
            while (Id3TagHeader.HasSignature(prefix.Span[..read]));
            return (read, ReplayCursor(source));
        }

        private static async ValueTask<(int Read, IByteSource Replay)> ReadAfterId3SequentialAsync(
            IByteSource source, Memory<byte> prefix, int read, int maxProbeBytes,
            MediaBufferAllocator allocator, CancellationToken token)
        {
            using WritableMediaBuffer header = allocator.Allocate(Id3TagHeader.HeaderBytes);
            WritableMediaBuffer? buffered = null;
            int offset = 0;
            try
            {
                do
                {
                    (Id3TagHeader tag, int headerRead) = await ReadId3TagAsync(source, prefix, read, header.Memory, offset,
                        maxProbeBytes, token).ConfigureAwait(false);
                    int end = ValidateId3End(source, prefix.Length, offset, tag, maxProbeBytes);
                    int required = end + prefix.Length;
                    if (buffered is null || buffered.Memory.Length < required)
                    {
                        int capacity = (int)Math.Min(maxProbeBytes, (buffered?.Memory.Length ?? 0) * 2L);
                        WritableMediaBuffer next = allocator.Allocate(Math.Max(required, capacity));
                        buffered?.Memory[..offset].CopyTo(next.Memory);
                        buffered?.Dispose();
                        buffered = next;
                    }
                    header.Memory.CopyTo(buffered.Memory[offset..]);
                    prefix[..read].CopyTo(buffered.Memory[offset..]);
                    int consumed = offset + Math.Max(read, headerRead);
                    consumed += await ReadAsync(source, buffered.Memory[consumed..required], token).ConfigureAwait(false);
                    if (consumed < end)
                    {
                        throw new InvalidDataException("The input ends within its ID3 tag.");
                    }
                    read = consumed - end;
                    buffered.Memory.Slice(end, read).CopyTo(prefix);
                    offset = end;
                }
                while (Id3TagHeader.HasSignature(prefix.Span[..read]));
                using MediaBuffer complete = buffered!.Publish();
                return (read, new PrefixByteSource(source, complete, offset + read, leaveOpen: true));
            }
            finally
            {
                buffered?.Dispose();
            }
        }

        private static async ValueTask<(Id3TagHeader Tag, int HeaderRead)> ReadId3TagAsync(IByteSource source,
            ReadOnlyMemory<byte> prefix, int read, Memory<byte> header, int offset, int maxProbeBytes, CancellationToken token)
        {
            if (maxProbeBytes - offset < Id3TagHeader.HeaderBytes)
            {
                throw new NotSupportedException("The ID3 header exceeds the configured probe limit.");
            }
            int headerRead = Math.Min(read, Id3TagHeader.HeaderBytes);
            prefix[..headerRead].CopyTo(header);
            headerRead += await ReadAtOffsetAsync(source, header[headerRead..], offset + headerRead, token).ConfigureAwait(false);
            return (Id3TagHeader.Read(header.Span[..headerRead], maxProbeBytes - offset), headerRead);
        }

        private static int ValidateId3End(IByteSource source, int prefixLength, int offset,
            Id3TagHeader tag, int maxProbeBytes)
        {
            int end = offset + tag.EncodedBytes;
            if (prefixLength > maxProbeBytes - end)
            {
                throw new NotSupportedException("The signature after the ID3 tag exceeds the configured probe limit.");
            }
            if (source.Length is long length && end > length)
            {
                throw new InvalidDataException("The ID3 tag exceeds the input length.");
            }
            return end;
        }
    }
}
