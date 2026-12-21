// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Ape;
using Mediana.Containers.Id3;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.IO;

namespace Mediana.Containers.Adts
{
    internal static class AdtsMetadata
    {
        internal static async ValueTask<Id3Tag> ReadTagsAsync(IByteSource source, Memory<byte> prefix,
            MediaBufferAllocator allocator, Id3ReadLimits limits, CancellationToken token,
            MediaBufferBuilder? encodedTags = null, long sourceOffset = 0)
        {
            using WritableMediaBuffer scratch = allocator.Allocate(2 * Id3TagHeader.HeaderBytes);
            prefix.CopyTo(scratch.Memory);
            Id3Tag tag = await Id3Tag.ReadAsync(source, scratch.Memory, prefix.Length, allocator, limits, token,
                encodedTags, sourceOffset).ConfigureAwait(false);
            scratch.Memory[..prefix.Length].CopyTo(prefix);
            return tag;
        }

        internal static bool HasTrailerPrefix(ReadOnlySpan<byte> prefix) =>
            Id3v1Metadata.HasSignature(prefix) || ApeTag.HasSignaturePrefix(prefix);

        internal static async ValueTask<IEnumerable<MediaTag>> ReadTrailerAsync(IByteSource source, Memory<byte> prefix,
            long offset, MediaBufferAllocator allocator, Id3ReadLimits limits, CancellationToken token)
        {
            long remainingBytes = limits.MaximumBytes;
            IReadOnlyList<MediaTag> tags = [];
            if (ApeTag.HasSignaturePrefix(prefix.Span))
            {
                int bytes;
                (tags, bytes) = await ApeTag.ReadAsync(source, prefix, offset, allocator, remainingBytes,
                    limits.MaximumFrames, limits.MaximumTextBytes, token).ConfigureAwait(false);
                remainingBytes -= bytes;
                if (await source.ReadAsync(prefix[..1], token).ConfigureAwait(false) == 0)
                {
                    token.ThrowIfCancellationRequested();
                    return tags;
                }
                await source.ReadExactlyAsync(prefix[1..], token).ConfigureAwait(false);
                if (!Id3v1Metadata.HasSignature(prefix.Span))
                {
                    throw new InvalidDataException("Unexpected data after the ADTS APEv2 trailer.");
                }
            }
            Id3v1Metadata trailer = await ReadId3v1Async(source, prefix, allocator, remainingBytes, token).ConfigureAwait(false);
            return tags.Concat(trailer.GetTags());
        }

        private static async ValueTask<Id3v1Metadata> ReadId3v1Async(IByteSource source, Memory<byte> prefix,
            MediaBufferAllocator allocator, long remainingBytes, CancellationToken token)
        {
            if (Id3v1Metadata.EncodedBytes > remainingBytes)
            {
                throw new NotSupportedException("The ID3 trailer exceeds the configured metadata limit.");
            }
            using WritableMediaBuffer scratch = allocator.Allocate(Id3v1Metadata.EncodedBytes);
            prefix.CopyTo(scratch.Memory);
            await source.ReadExactlyAsync(scratch.Memory[prefix.Length..], token).ConfigureAwait(false);
            if (await source.ReadAsync(prefix[..1], token).ConfigureAwait(false) != 0)
            {
                throw new InvalidDataException("Data follows the ADTS ID3v1 trailer.");
            }
            token.ThrowIfCancellationRequested();
            return Id3v1Metadata.Read(scratch.Memory.Span);
        }

        internal static IEnumerable<MediaTag> Tags(Id3Tag? leading, IEnumerable<MediaTag>? trailer)
        {
            IReadOnlyList<MediaTag> tags = leading?.Tags ?? [];
            return trailer is null ? tags : tags.Concat(trailer);
        }
    }
}
