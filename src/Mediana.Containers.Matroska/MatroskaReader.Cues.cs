// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    public partial class MatroskaReader
    {
        /// <summary>Read declarations and video cues without a full packet index. Requires ordered video Cues
        /// and a declared duration. SeekHead allows skipping the cluster chain. Validate the chosen cues when opening a window.</summary>
        public static ValueTask<IContainerCueIndex> OpenCueIndexAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, int videoStreamIndex, MatroskaReadOptions? options = null,
            CancellationToken cancellationToken = default) =>
            OpenCuesAsync(source, allocator, videoStreamIndex, options, cancellationToken);

        internal static async ValueTask<IContainerCueIndex> OpenCuesAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, int? videoStreamIndex, MatroskaReadOptions? options, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegative(videoStreamIndex ?? 0, nameof(videoStreamIndex));
            options ??= new();
            options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            MatroskaClusterDirectory directory = new(allocator, options.MaxIndexBytes);
            bool transferred = false;
            try
            {
                MatroskaDocument document = await ReadSegmentAsync(source, allocator, options, directory,
                    cancellationToken, cuesOnly: true).ConfigureAwait(false);
                int selected = videoStreamIndex ?? new ContainerStreamSelection(Core.MediaKind.Video)
                    .Find(document.Configurations.Select(item => item.Stream))?.StreamIndex
                    ?? throw new NotSupportedException("The input contains no video stream.");
                MatroskaCueIndex index = new(source, allocator, selected, options, document, directory, cancellationToken);
                transferred = true;
                return index;
            }
            finally
            {
                if (!transferred) { directory.Dispose(); }
            }
        }

        private static async ValueTask<long?> LocateCuesAsync(MatroskaMetadataReader reader, EbmlElement segment,
            EbmlElement head, CancellationToken token)
        {
            long offset = head.DataOffset;
            while (await reader.ReadChildAsync(head, offset, token).ConfigureAwait(false) is EbmlElement entry)
            {
                offset = entry.EndOffset!.Value;
                if (entry.Id != 0x4DBB) { continue; }
                bool cues = false;
                ulong? position = null;
                long cursor = entry.DataOffset;
                while (await reader.ReadChildAsync(entry, cursor, token).ConfigureAwait(false) is EbmlElement field)
                {
                    cursor = field.EndOffset!.Value;
                    if (field.Id == 0x53AB && field.DataSize == 4)
                    {
                        cues = await reader.ReadUnsignedAsync(field, 0, token).ConfigureAwait(false) == 0x1C53BB6B;
                    }
                    if (field.Id == 0x53AC)
                    {
                        position = await reader.ReadUnsignedAsync(field, 0, token).ConfigureAwait(false);
                    }
                }
                if (cues && position is ulong relative && relative <= (ulong)(long.MaxValue - segment.DataOffset))
                {
                    return segment.DataOffset + (long)relative;
                }
            }
            return null;
        }

        internal int LocateCuePacket(int stream, MediaTimestamp time, CancellationToken token)
        {
            long count = index.GetPacketCount(stream);
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                MatroskaPacketTiming timing = packets.GetTiming(index.Locate(stream, i), i);
                if (timing.IsKeyFrame && timing.StoredPresentationNanoseconds == time.Value) { return i; }
            }
            throw new InvalidDataException("The Matroska cue does not address a video keyframe in the selected clusters.");
        }
    }
}
