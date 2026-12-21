// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Id3;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.Containers.Flac
{
    public partial class FlacReader
    {
        private Id3v1Metadata? trailingTag;
        private long? audioEndOffset;
        private bool inspectForwardTrailer;
        private bool forwardSourceEnded;
        private int bufferedTrailerBytes;

        private int AudioBufferBytes => inspectForwardTrailer
            ? Math.Max(options.PacketBytes, Id3v1Metadata.EncodedBytes + 1)
            : options.PacketBytes;

        private async ValueTask InitializeTrailerAsync(CancellationToken token)
        {
            if (id3Tag is null)
            {
                return;
            }
            if (source is not IRandomAccessByteSource random || source.Length is not long length)
            {
                inspectForwardTrailer = true;
                return;
            }
            int bytes = Id3v1Metadata.EncodedBytes;
            if (length - position < bytes)
            {
                return;
            }
            long offset = length - bytes;
            await random.ReadRequiredAtAsync(offset, scratch.Memory[..bytes], token).ConfigureAwait(false);
            if (Id3v1Metadata.HasSignature(scratch.Memory.Span[..bytes]))
            {
                trailingTag = Id3v1Metadata.Read(scratch.Memory.Span[..bytes]);
                audioEndOffset = offset;
            }
        }

        private void SetContainerInfo()
        {
            MediaDuration? duration = Duration;
            IReadOnlyList<FlacComment> comments = Comments;
            IReadOnlyList<MediaTag> leading = id3Tag?.Tags ?? [];
            Id3v1Metadata? trailing = trailingTag;
            info = new Lazy<ContainerInfo>(() => new ContainerInfo("flac", duration, leading
                .Concat(comments.Select(comment => new MediaTag("vorbis", comment.Name, comment.Value)))
                .Concat(trailing?.GetTags() ?? [])));
        }

        private ValueTask<int> ReadAudioAsync(Memory<byte> destination, CancellationToken token)
        {
            if (inspectForwardTrailer)
            {
                return ReadWithForwardTrailerAsync(destination, token);
            }
            if (audioEndOffset is long end)
            {
                int bytes = (int)Math.Min(destination.Length, end - position);
                if (bytes == 0)
                {
                    return ValueTask.FromResult(0);
                }
                destination = destination[..bytes];
            }
            return ReadAudioBytesAsync(destination, token);
        }

        private async ValueTask<int> ReadWithForwardTrailerAsync(Memory<byte> destination, CancellationToken token)
        {
            int trailerBytes = Id3v1Metadata.EncodedBytes;
            int buffered = bufferedTrailerBytes;
            scratch.Memory[..buffered].CopyTo(destination);
            while (!forwardSourceEnded && buffered <= trailerBytes)
            {
                int read = await ReadAudioBytesAsync(destination[buffered..], token).ConfigureAwait(false);
                buffered += read;
                forwardSourceEnded = read == 0;
            }
            if (forwardSourceEnded && buffered == trailerBytes && Id3v1Metadata.HasSignature(destination.Span[..buffered]))
            {
                trailingTag = Id3v1Metadata.Read(destination.Span[..buffered]);
                bufferedTrailerBytes = 0;
                SetContainerInfo();
                return 0;
            }
            int available = forwardSourceEnded ? buffered : buffered - trailerBytes;
            int emitted = Math.Min(available, options.PacketBytes);
            bufferedTrailerBytes = buffered - emitted;
            destination.Slice(emitted, bufferedTrailerBytes).CopyTo(scratch.Memory);
            return emitted;
        }

        private async ValueTask<int> ReadAudioBytesAsync(Memory<byte> destination, CancellationToken token)
        {
            int count = await source.ReadAsync(destination, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (count < 0 || count > destination.Length)
            {
                throw new InvalidDataException("The FLAC source returned an invalid read length.");
            }
            position = checked(position + count);
            return count;
        }
    }
}
