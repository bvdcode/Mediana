// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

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

        internal static async ValueTask<Id3v1Metadata> ReadTrailerAsync(IByteSource source, Memory<byte> prefix,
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

        internal static IEnumerable<MediaTag> Tags(Id3Tag? leading, Id3v1Metadata? trailer)
        {
            IReadOnlyList<MediaTag> tags = leading?.Tags ?? [];
            return trailer.HasValue ? tags.Concat(trailer.Value.GetTags()) : tags;
        }
    }
}
