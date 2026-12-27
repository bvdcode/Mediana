// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Hls
{
    internal static class HlsTrackPlanner
    {
        internal static bool ShouldCopy(HlsTrackMode mode, string? unsupported) => mode switch
        {
            HlsTrackMode.Automatic => unsupported is null,
            HlsTrackMode.Copy when unsupported is null => true,
            HlsTrackMode.Copy => throw new NotSupportedException(unsupported),
            HlsTrackMode.Encode => false,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };

        internal static bool NeedsAudioPreparation(IReadOnlyList<EncodedStreamInfo> streams,
            MediaBufferAllocator allocator, HlsVodOptions options, bool declarationsOnly) =>
            options.AacPreparation is not null && !ShouldCopy(options.AudioMode,
                new HlsTrackCompatibility(allocator, options).Audio(SelectAudio(streams, options)!, declarationsOnly));

        internal static HlsVodOptions PreparedAudio(HlsVodOptions options, HlsAacEncoding encoding) =>
            options with { AacPreparation = null, AudioEncoding = encoding, RequireAac = true };

        internal static EncodedStreamInfo? SelectAudio(IReadOnlyList<EncodedStreamInfo> streams, HlsVodOptions options)
        {
            int? audioIndex = options.AudioStreamIndex ?? options.AudioEncoding?.SourceStreamIndex;
            if (audioIndex is int index) { return Select(streams, index, MediaKind.Audio); }
            if (options.AudioMode != HlsTrackMode.Automatic)
            {
                throw new ArgumentException("Select an audio stream before requesting an audio operation.", nameof(options));
            }
            return null;
        }

        internal static EncodedStreamInfo SelectVideo(IReadOnlyList<EncodedStreamInfo> streams, int index) =>
            Select(streams, index, MediaKind.Video);

        internal static HlsAacEncoding? ResolveAudio(EncodedStreamInfo? audio, MediaBufferAllocator allocator,
            HlsVodOptions options, out string? reason, bool declarationsOnly = false)
        {
            reason = audio is null ? null : new HlsTrackCompatibility(allocator, options).Audio(audio, declarationsOnly);
            if (audio is null || ShouldCopy(options.AudioMode, reason)) { return null; }
            return options.AudioEncoding ?? throw new NotSupportedException($"Supply audio encoding settings. {reason}");
        }

        private static EncodedStreamInfo Select(IReadOnlyList<EncodedStreamInfo> streams, int index, MediaKind kind) =>
            streams.SingleOrDefault(item => item.StreamIndex == index && item.Kind == kind)
                ?? throw new ArgumentException($"There is no {kind} track at stream index {index}.", nameof(index));
    }
}
