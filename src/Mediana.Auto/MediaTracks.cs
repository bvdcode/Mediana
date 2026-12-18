// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana
{
    internal record MediaTracks(EncodedStreamInfo? Video, EncodedStreamInfo? Audio)
    {
        internal static MediaTracks Select(IReadOnlyList<EncodedStreamInfo> streams, MediaRenditionOptions options,
            bool audioOnly = false)
        {
            EncodedStreamInfo? video = audioOnly ? null : Find(MediaKind.Video, options.VideoStreamIndex);
            EncodedStreamInfo? audio = options.IncludeAudio ? Find(MediaKind.Audio, options.AudioStreamIndex) : null;
            if (video is null && (options.Resize || options.EncodeVideo || options is MediaHlsOptions))
            {
                throw new NotSupportedException("The requested output requires a video stream.");
            }
            if (audio is null && (video is null || options.EncodeAudio))
            {
                throw new NotSupportedException("The requested output requires an audio stream.");
            }
            return new(video, audio);

            EncodedStreamInfo? Find(MediaKind kind, int? index)
            {
                EncodedStreamInfo? match = streams.FirstOrDefault(stream =>
                    stream.Kind == kind && (index is null || stream.StreamIndex == index));
                if (match is null && index.HasValue)
                {
                    throw new ArgumentException($"Stream {index} is not a {kind} stream.", nameof(options));
                }
                return match;
            }
        }
    }
}
