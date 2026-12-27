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
