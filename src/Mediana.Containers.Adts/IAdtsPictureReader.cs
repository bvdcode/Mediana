// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Id3;
using Mediana.Core.Memory;

namespace Mediana.Containers.Adts
{
    internal interface IAdtsPictureReader : IContainerPictureReader
    {
        Id3Tag? LeadingTag { get; }

        IReadOnlyList<ContainerPictureInfo> IContainerPictureReader.Pictures => LeadingTag?.Pictures ?? [];

        ValueTask<int> IContainerPictureReader.ReadPicturePrefixAsync(int pictureIndex, Memory<byte> destination,
            CancellationToken cancellationToken)
        {
            using MediaBuffer picture = RetainPicture(pictureIndex, cancellationToken);
            int length = Math.Min(picture.Memory.Length, destination.Length);
            picture.Memory[..length].CopyTo(destination);
            return ValueTask.FromResult(length);
        }

        ValueTask<MediaBuffer> IContainerPictureReader.ReadPictureAsync(int pictureIndex, CancellationToken cancellationToken) =>
            ValueTask.FromResult(RetainPicture(pictureIndex, cancellationToken));

        private MediaBuffer RetainPicture(int pictureIndex, CancellationToken token)
        {
            Id3Tag? tag = LeadingTag;
            token.ThrowIfCancellationRequested();
            ArgumentOutOfRangeException.ThrowIfNegative(pictureIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(pictureIndex, tag?.Pictures.Count ?? 0);
            return tag!.ReadPicture(pictureIndex);
        }
    }
}
