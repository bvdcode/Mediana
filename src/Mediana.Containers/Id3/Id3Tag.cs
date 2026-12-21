// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.IO;

namespace Mediana.Containers.Id3
{
    internal class Id3Tag : IDisposable
    {
        private readonly List<MediaBuffer> images = [];

        private Id3Tag(List<MediaTag> tags, List<ContainerPictureInfo> pictures)
        {
            Tags = tags.AsReadOnly();
            Pictures = pictures.AsReadOnly();
        }

        public long EncodedBytes { get; private set; }
        public Id3ReadLimits RemainingLimits { get; private set; }
        public IReadOnlyList<MediaTag> Tags { get; }
        public IReadOnlyList<ContainerPictureInfo> Pictures { get; }

        /// <summary>Consumes consecutive tags, replacing the initial signature in scratch with the same number of payload bytes.</summary>
        public static async ValueTask<Id3Tag> ReadAsync(IByteSource source, Memory<byte> scratch, int signatureLength,
            MediaBufferAllocator allocator, Id3ReadLimits limits, CancellationToken cancellationToken,
            MediaBufferBuilder? encodedTags = null, long sourceOffset = 0)
        {
            const int headerBytes = Id3TagHeader.HeaderBytes;
            List<MediaTag> tags = [];
            List<ContainerPictureInfo> pictures = [];
            Id3Tag result = new(tags, pictures);
            bool complete = false;
            try
            {
                do
                {
                    await source.ReadExactlyAsync(scratch[signatureLength..headerBytes], cancellationToken).ConfigureAwait(false);
                    Id3TagHeader header = Id3TagHeader.Read(scratch.Span[..headerBytes], limits.MaximumBytes);
                    if (source.Length is long length && header.EncodedBytes > length - sourceOffset - result.EncodedBytes)
                    {
                        throw new InvalidDataException("The ID3 tag exceeds the input length.");
                    }
                    using WritableMediaBuffer body = allocator.Allocate(Math.Max(1, header.BodyBytes));
                    await source.ReadExactlyAsync(body.Memory[..header.BodyBytes], cancellationToken).ConfigureAwait(false);
                    if (header.HasFooter)
                    {
                        await source.ReadExactlyAsync(scratch.Slice(headerBytes, headerBytes), cancellationToken).ConfigureAwait(false);
                        Id3TagHeader.ValidateFooter(scratch.Span[..headerBytes], scratch.Span.Slice(headerBytes, headerBytes));
                    }
                    if (encodedTags is not null)
                    {
                        // Unsynchronisation removal in the frame parser can change the original bytes.
                        AppendEncodedTag(encodedTags, header, scratch.Span, body.Span);
                    }
                    (IReadOnlyList<MediaTag> text, IReadOnlyList<Id3Picture> covers, int frames) =
                        Id3TagParser.Read(body.Memory.Span[..header.BodyBytes], header.Version, header.Flags, limits, cancellationToken);
                    tags.AddRange(text);
                    if (covers.Count != 0)
                    {
                        using MediaBuffer storage = body.Publish();
                        foreach (Id3Picture cover in covers)
                        {
                            result.images.Add(storage.Slice(cover.Offset, cover.Info.ByteLength));
                            pictures.Add(cover.Info);
                        }
                    }
                    result.EncodedBytes += header.EncodedBytes;
                    limits = limits with
                    {
                        MaximumBytes = limits.MaximumBytes - header.EncodedBytes,
                        MaximumFrames = limits.MaximumFrames - frames,
                        MaximumPictures = limits.MaximumPictures - covers.Count
                    };
                    await source.ReadExactlyAsync(scratch[..signatureLength], cancellationToken).ConfigureAwait(false);
                }
                while (Id3TagHeader.HasSignature(scratch.Span[..signatureLength]));
                result.RemainingLimits = limits;
                complete = true;
                return result;
            }
            finally
            {
                if (!complete)
                {
                    result.Dispose();
                }
            }
        }

        private static void AppendEncodedTag(MediaBufferBuilder destination, Id3TagHeader header,
            ReadOnlySpan<byte> headers, ReadOnlySpan<byte> body)
        {
            const int size = Id3TagHeader.HeaderBytes;
            Span<byte> tag = destination.Append(header.EncodedBytes, header.EncodedBytes);
            headers[..size].CopyTo(tag);
            body[..header.BodyBytes].CopyTo(tag[size..]);
            if (header.HasFooter)
            {
                headers.Slice(size, size).CopyTo(tag[^size..]);
            }
        }

        public MediaBuffer ReadPicture(int index) => images[index].Retain();

        public void Dispose()
        {
            foreach (MediaBuffer image in images)
            {
                image.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}
