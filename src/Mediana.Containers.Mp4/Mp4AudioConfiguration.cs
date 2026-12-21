// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.IO;

using Mediana.Formats.Audio;

using Mediana.Formats;

namespace Mediana.Containers.Mp4
{
    internal static class Mp4AudioConfiguration
    {
        public static async ValueTask ReadAsync(Mp4Movie movie, IRandomAccessByteSource source,
            MediaBufferAllocator allocator, Mp4ReadOptions options, CancellationToken cancellationToken)
        {
            for (int index = 0; index < movie.Tracks.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Mp4TrackInfo track = movie.Tracks[index];
                if (track.Stream.CodecId != Mp3FrameHeader.CodecId)
                {
                    continue;
                }
                movie.Tracks[index] = await ReadMp3Async(track, movie.Tables[index], source, allocator, options,
                    cancellationToken).ConfigureAwait(false);
            }
        }

        private static async ValueTask<Mp4TrackInfo> ReadMp3Async(Mp4TrackInfo track, IMp4SampleIndex table,
            IRandomAccessByteSource source, MediaBufferAllocator allocator, Mp4ReadOptions options, CancellationToken cancellationToken)
        {
            if (track.SampleCount == 0 || options.MaxCodecConfigurationBytes < Mp3FrameHeader.HeaderBytes)
            {
                throw new NotSupportedException("MP4 MP3 configuration requires a first frame and a four-byte configuration budget.");
            }
            Mp4SampleLocation first = table.CreateCursor().Current;
            if (first.Size < Mp3FrameHeader.HeaderBytes)
            {
                throw new InvalidDataException("The first MP4 MPEG audio sample has a truncated frame header.");
            }
            using WritableMediaBuffer bytes = allocator.Allocate(Mp3FrameHeader.HeaderBytes);
            await source.ReadRequiredAtAsync(first.Offset, bytes.Memory, cancellationToken).ConfigureAwait(false);
            Mp3FrameHeader header = Mp3FrameHeader.Read(bytes.Memory.Span);
            if (header.FrameBytes != first.Size)
            {
                throw new NotSupportedException("MP4 MP3 samples must contain one complete Layer III frame.");
            }
            EncodedStreamInfo stream = new(track.Stream.StreamIndex, MediaKind.Audio, Mp3FrameHeader.CodecId, StreamFormats.Mp3,
                track.Stream.TimeBase, bytes.Memory.Span, codedDuration: track.Stream.CodedDuration);
            return track.WithStream(stream);
        }
    }
}
