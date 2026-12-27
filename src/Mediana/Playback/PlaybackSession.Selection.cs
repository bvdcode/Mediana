// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana
{
    public partial class PlaybackSession
    {
        /// <summary>Switches indexed video at the current position without changing the audio cursor.
        /// Pass null for audio-only playback. The original clock origin stays fixed.</summary>
        public async ValueTask SelectVideoStreamAsync(int? streamIndex, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                RequireActive();
                cancellationToken.ThrowIfCancellationRequested();
                if (video?.Stream.StreamIndex == streamIndex)
                {
                    return;
                }
                CheckSelection(streamIndex, audio);
                PlaybackVideoTrack? replacement = streamIndex is int index
                    ? engine.OpenPlaybackVideo(container, MediaEngine.SelectPlaybackStream(container, MediaKind.Video, index)!,
                        budget, cancellationToken)
                    : null;
                video = await ReplaceAsync(video, replacement, cancellationToken).ConfigureAwait(false);
                UpdateSelection();
            }
            finally
            {
                Exit();
            }
        }

        /// <summary>Switches to another indexed audio stream at the current position. Null mutes audio when video is selected.
        /// Discard queued audio at the device before switching. The original playback origin stays fixed.</summary>
        public ValueTask SelectAudioStreamAsync(int? streamIndex, CancellationToken cancellationToken = default) =>
            SelectAudioAsync(streamIndex, null, cancellationToken);

        /// <summary>Switches to two same-rate mono streams at the current position.
        /// The callback receives interleaved float32 stereo under the left stream index.</summary>
        public ValueTask SelectStereoAudioAsync(int leftStreamIndex, int rightStreamIndex, CancellationToken cancellationToken = default) =>
            SelectAudioAsync(leftStreamIndex, rightStreamIndex, cancellationToken);

        private async ValueTask SelectAudioAsync(int? streamIndex, int? rightIndex, CancellationToken token)
        {
            Enter();
            try
            {
                RequireActive();
                token.ThrowIfCancellationRequested();
                if (audio?.Stream.StreamIndex == streamIndex && audio?.RightStream?.StreamIndex == rightIndex)
                {
                    return;
                }
                CheckSelection(streamIndex, video);
                IPlaybackAudio? replacement = streamIndex is int index
                    ? engine.OpenPlaybackAudio(container, MediaEngine.SelectPlaybackStream(container, MediaKind.Audio, index)!,
                        rightIndex, budget, token)
                    : null;
                audio = await ReplaceAsync(audio, replacement, token).ConfigureAwait(false);
                UpdateSelection();
            }
            finally
            {
                Exit();
            }
        }

        private void CheckSelection(int? streamIndex, IPlaybackTrack? other)
        {
            if (!container.CanReadPacketsAt)
            {
                throw new NotSupportedException("Track switching requires an indexed reader.");
            }
            if (streamIndex is null && other is null)
            {
                throw new InvalidOperationException("Cannot disable the only playback track.");
            }
        }

        private async ValueTask<T?> ReplaceAsync<T>(T? current, T? replacement, CancellationToken token)
            where T : class, IPlaybackTrack
        {
            try
            {
                await PrepareReplacementAsync(replacement, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                faulted = true;
                current?.Dispose();
                T? selected = replacement;
                replacement = null;
                return selected;
            }
            finally
            {
                replacement?.Dispose();
            }
        }

        private async ValueTask PrepareReplacementAsync<T>(T? replacement, CancellationToken token)
            where T : class, IPlaybackTrack
        {
            if (replacement is { CanSeek: false })
            {
                throw new NotSupportedException("The selected playback track cannot seek.");
            }
            if (Origin is null)
            {
                faulted = true;
                await PrepareAsync(token).ConfigureAwait(false);
                faulted = false;
            }
            if (replacement is not null && Origin is MediaTimestamp origin)
            {
                MediaTimestamp target = PlaybackClock.Add(origin, new MediaDuration(Position.Ticks, TimeBase.TimeSpanTicks));
                await replacement.SeekAsync(target, token).ConfigureAwait(false);
                await replacement.PrepareAsync(token).ConfigureAwait(false);
            }
        }

        private void UpdateSelection()
        {
            Duration = (video?.EndKnown ?? true) && (audio?.EndKnown ?? true) ? GetDuration(AudioLead) : null;
            HasEnded = Duration is TimeSpan length && Position >= length;
            faulted = false;
        }
    }
}
