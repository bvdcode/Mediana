// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana
{
    public partial class PlaybackSession
    {
        /// <summary>Repositions relative to the original presentation origin. The next advance delivers the
        /// picture covering the target and audio beginning at the first sample on or after it.</summary>
        public async ValueTask SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
        {
            await RepositionAsync(position, null, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Restarts at the presentation origin. Progressive readers reopen from retained input
        /// and recreate the decoders without resetting the operation budgets.</summary>
        public ValueTask RewindAsync(CancellationToken cancellationToken = default) => SeekAsync(TimeSpan.Zero, cancellationToken);

        /// <summary>Returns an owned picture and aligns the playback clock and audio to its presentation time.
        /// The next advance continues after that picture. If no picture is available, returns null and
        /// positions any remaining audio at the requested time. Dispose the returned picture after use.</summary>
        public ValueTask<VideoFrame?> SeekFrameAsync(TimeSpan position,
            PlaybackFrameSelection selection = PlaybackFrameSelection.AtOrAfter, CancellationToken cancellationToken = default)
        {
            return selection switch
            {
                PlaybackFrameSelection.AtOrAfter or PlaybackFrameSelection.PreviousRandomAccess =>
                    RepositionAsync(position, selection, cancellationToken),
                _ => throw new ArgumentOutOfRangeException(nameof(selection))
            };
        }

        private async ValueTask<VideoFrame?> RepositionAsync(TimeSpan position, PlaybackFrameSelection? selection,
            CancellationToken token)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(position, TimeSpan.Zero);
            Enter();
            try
            {
                RequireActive();
                if (position == TimeSpan.Zero && selection is null && CanRewind)
                {
                    faulted = true;
                    await RewindCoreAsync(token).ConfigureAwait(false);
                    faulted = false;
                    return null;
                }
                if (!CanSeek)
                {
                    throw new NotSupportedException("One or more playback tracks cannot seek.");
                }
                if (selection.HasValue && video is null)
                {
                    throw new InvalidOperationException("Frame selection requires an active video track.");
                }
                faulted = true;
                if (Origin is null)
                {
                    await PrepareAsync(token).ConfigureAwait(false);
                }
                VideoFrame? picture = await SeekCoreAsync(position, token, selection).ConfigureAwait(false);
                faulted = false;
                return picture;
            }
            finally
            {
                Exit();
            }
        }

        private async ValueTask RewindCoreAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (CanSeek)
            {
                if (Origin is null) { await PrepareAsync(token).ConfigureAwait(false); }
                await SeekCoreAsync(TimeSpan.Zero, token).ConfigureAwait(false);
                return;
            }
            PlaybackOptions selection = new()
            {
                EnableVideo = video is not null,
                EnableAudio = audio is not null,
                VideoStreamIndex = VideoStream?.StreamIndex,
                AudioStreamIndex = AudioStream?.StreamIndex,
                RightAudioStreamIndex = RightAudioStream?.StreamIndex
            };
            MediaResourceCleanup.DisposeAll(DetachTracks());
            await container.RewindAsync(token).ConfigureAwait(false);
            (video, audio, router) = engine.OpenPlaybackTracks(container, selection, budget, token);
            Position = TimeSpan.Zero;
            HasEnded = false;
        }

        private async ValueTask<VideoFrame?> SeekCoreAsync(TimeSpan position, CancellationToken token,
            PlaybackFrameSelection? selection = null)
        {
            token.ThrowIfCancellationRequested();
            if (Origin is not MediaTimestamp origin || Duration is TimeSpan length && position >= length)
            {
                video?.Finish();
                audio?.Finish();
                Position = Duration ?? TimeSpan.Zero;
                HasEnded = true;
                return null;
            }

            MediaTimestamp target = PlaybackClock.Add(origin, new MediaDuration(position.Ticks, TimeBase.TimeSpanTicks));
            if (selection is PlaybackFrameSelection mode)
            {
                await video!.PrepareSelectionAsync(PlaybackClock.At(origin) + position, origin, mode, token).ConfigureAwait(false);
                if (video.Pending?.Timestamp is MediaTimestamp selected)
                {
                    target = selected;
                    position = PlaybackClock.At(selected) - PlaybackClock.At(origin);
                }
            }
            else if (video is not null)
            {
                await video.SeekAsync(target, token).ConfigureAwait(false);
            }
            if (audio is not null)
            {
                await audio.SeekAsync(target, token).ConfigureAwait(false);
            }
            Position = position;
            HasEnded = false;
            return selection.HasValue && video!.Pending is not null ? video.Take() : null;
        }
    }
}
