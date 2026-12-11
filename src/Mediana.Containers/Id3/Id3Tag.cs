// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.IO;

namespace Mediana.Containers.Id3
{
    internal class Id3Tag(int encodedBytes, IReadOnlyList<MediaTag> tags, IReadOnlyList<Id3Picture> pictures,
        MediaBuffer? body) : IDisposable
    {
        public int EncodedBytes { get; } = encodedBytes;
        public IReadOnlyList<MediaTag> Tags { get; } = tags;
        public IReadOnlyList<Id3Picture> Pictures { get; } = pictures;

        public static async ValueTask<Id3Tag> ReadAsync(IByteSource source, Memory<byte> scratch, MediaBufferAllocator allocator,
            Id3ReadLimits limits, CancellationToken cancellationToken)
        {
            const int signatureBytesRead = 4;
            int headerBytes = Id3TagHeader.HeaderBytes;
            await source.ReadExactlyAsync(scratch[signatureBytesRead..headerBytes], cancellationToken).ConfigureAwait(false);
            Id3TagHeader header = Id3TagHeader.Read(scratch.Span[..headerBytes], limits.MaximumBytes);
            using WritableMediaBuffer tagBody = allocator.Allocate(Math.Max(1, header.BodyBytes));
            await source.ReadExactlyAsync(tagBody.Memory[..header.BodyBytes], cancellationToken).ConfigureAwait(false);
            (IReadOnlyList<MediaTag> tags, IReadOnlyList<Id3Picture> pictures) =
                Id3TagParser.Read(tagBody.Memory.Span[..header.BodyBytes], header.Version, header.Flags, limits, cancellationToken);
            if (header.HasFooter)
            {
                await source.ReadExactlyAsync(scratch.Slice(headerBytes, headerBytes), cancellationToken).ConfigureAwait(false);
                Id3TagHeader.ValidateFooter(scratch.Span[..headerBytes], scratch.Span.Slice(headerBytes, headerBytes));
            }
            return new Id3Tag(header.EncodedBytes, tags, pictures, pictures.Count == 0 ? null : tagBody.Publish());
        }

        public MediaBuffer ReadPicture(int index)
        {
            Id3Picture picture = Pictures[index];
            return (body ?? throw new InvalidOperationException("ID3 picture storage is missing."))
                .Slice(picture.Offset, picture.Info.ByteLength);
        }

        public void Dispose()
        {
            body?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
