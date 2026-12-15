// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana
{
    /// <summary>Single-consumer playback on an application-supplied clock. Calls must not overlap.
    /// A callback borrows the frame until it returns. Retain the audio or video to use it later.
    /// A failed or cancelled advance or seek requires disposal. Source ownership stays with the caller.</summary>
    public class PlaybackSession : IAsyncDisposable
    {
        private readonly MediaEngine engine;
        private readonly ContainerSession container;
        private readonly MediaReadBudget budget;
        private readonly PlaybackOptions options;
        private readonly PlaybackVideoTrack? video;
        private IPlaybackAudio? audio;
        private bool disposed;
        private bool faulted;
        private int busy;

        internal PlaybackSession(MediaEngine engine, ContainerSession container, MediaReadBudget budget,
            PlaybackVideoTrack? video, IPlaybackAudio? audio, PlaybackOptions options)
        {
            this.engine = engine;
            this.container = container;
            this.budget = budget;
            this.video = video;
            this.audio = audio;
            this.options = options;
            Streams = container.Streams;
            if ((video is null || video.Start.HasValue) && (audio is null || audio.Start.HasValue))
            {
                Origin = PlaybackClock.Earliest(video?.Start, audio?.Start);
                Duration = GetDuration();
            }
        }

        public IReadOnlyList<EncodedStreamInfo> Streams { get; }
        public EncodedStreamInfo? VideoStream => video?.Stream;
        public EncodedStreamInfo? AudioStream => audio?.Stream;
        /// <summary>Source of the right stereo channel when two mono streams are paired.</summary>
        public EncodedStreamInfo? RightAudioStream => audio?.RightStream;
        public bool CanSeek => (video?.CanSeek ?? true) && (audio?.CanSeek ?? true);
        public long AllocatedBufferBytes => container.AllocatedBufferBytes;
        /// <summary>First selected presentation time on the source clock. May need the first decoded frames.</summary>
        public MediaTimestamp? Origin { get; private set; }
        /// <summary>Duration of the selected tracks, known from presentation ranges or after draining the decoders.</summary>
        public TimeSpan? Duration { get; private set; }
        public TimeSpan Position { get; private set; }
        public long LoopCount { get; private set; }
        public bool HasEnded { get; private set; }

        /// <summary>Delivers all frames starting before the new position, plus the configured audio lead.
        /// Advances by elapsed media time. No background timer runs between calls.</summary>
        public async ValueTask AdvanceAsync(TimeSpan elapsed, Func<DecodedMediaFrame, CancellationToken, ValueTask> present,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(present);
            ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
            Enter();
            try
            {
                RequireActive();
                if (HasEnded) { return; }
                TimeSpan target = Position + elapsed;
                faulted = true;
                await AdvanceCoreAsync(target, present, cancellationToken).ConfigureAwait(false);
                faulted = false;
            }
            finally { Exit(); }
        }

        private async ValueTask AdvanceCoreAsync(TimeSpan target, Func<DecodedMediaFrame, CancellationToken, ValueTask> present,
            CancellationToken token)
        {
            await PrepareAsync(token).ConfigureAwait(false);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                TimeSpan origin = Origin is MediaTimestamp time ? PlaybackClock.At(time) : TimeSpan.Zero;
                TimeSpan? videoDue = video?.Next - origin;
                TimeSpan? audioDue = audio?.Next - origin - options.AudioLead;
                if (videoDue is null && audioDue is null)
                {
                    Duration = GetDuration();
                    if (target < Duration.Value)
                    {
                        Position = target;
                        return;
                    }
                    if (!options.Loop || Duration.Value == TimeSpan.Zero)
                    {
                        Position = Duration.Value;
                        HasEnded = true;
                        return;
                    }
                    target -= Duration.Value;
                    await SeekCoreAsync(TimeSpan.Zero, token).ConfigureAwait(false);
                    LoopCount = checked(LoopCount + 1);
                    await PrepareAsync(token).ConfigureAwait(false);
                    if (video?.Next is null && audio?.Next is null)
                    {
                        throw new InvalidDataException("No frames are available after restarting playback.");
                    }
                    continue;
                }
                bool sendAudio = audioDue.HasValue && (videoDue is null || audioDue <= videoDue);
                if ((sendAudio ? audioDue : videoDue) >= target)
                {
                    Position = target;
                    return;
                }
                if (sendAudio)
                {
                    using (DecodedMediaFrame frame = DecodedMediaFrame.OwnAudio(audio!.Stream.StreamIndex, audio.Take(token)))
                    {
                        await present(frame, token).ConfigureAwait(false);
                    }
                    await audio.PrepareAsync(token).ConfigureAwait(false);
                }
                else
                {
                    using (DecodedMediaFrame frame = DecodedMediaFrame.OwnVideo(video!.Stream.StreamIndex, video.Take()))
                    {
                        await present(frame, token).ConfigureAwait(false);
                    }
                    await video.PrepareAsync(token).ConfigureAwait(false);
                }
            }
        }

        /// <summary>Repositions relative to the original presentation origin. The next advance delivers the
        /// picture covering the target and audio beginning at the first sample on or after it.</summary>
        public async ValueTask SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(position, TimeSpan.Zero);
            Enter();
            try
            {
                RequireActive();
                if (!CanSeek) { throw new NotSupportedException("One or more playback tracks cannot seek."); }
                faulted = true;
                if (Origin is null) { await PrepareAsync(cancellationToken).ConfigureAwait(false); }
                await SeekCoreAsync(position, cancellationToken).ConfigureAwait(false);
                faulted = false;
            }
            finally { Exit(); }
        }

        public ValueTask RewindAsync(CancellationToken cancellationToken = default) => SeekAsync(TimeSpan.Zero, cancellationToken);

        private async ValueTask SeekCoreAsync(TimeSpan position, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Origin is not MediaTimestamp origin || Duration is TimeSpan length && position >= length)
            {
                video?.Finish();
                audio?.Finish();
                Position = Duration ?? TimeSpan.Zero;
                HasEnded = true;
                return;
            }
            MediaTimestamp target = PlaybackClock.Add(origin, new MediaDuration(position.Ticks, TimeBase.TimeSpanTicks));
            if (video is not null) { await video.SeekAsync(target, token).ConfigureAwait(false); }
            if (audio is not null) { await audio.SeekAsync(target, token).ConfigureAwait(false); }
            Position = position;
            HasEnded = false;
        }

        /// <summary>Switches to another indexed audio stream at the current position. Null mutes audio when video is selected.
        /// Discard queued audio at the device before switching. The original playback origin stays fixed.</summary>
        public ValueTask SelectAudioStreamAsync(int? streamIndex, CancellationToken cancellationToken = default) =>
            SelectAudioAsync(streamIndex, null, cancellationToken);

        /// <summary>Switches to two same-rate mono streams at the current position.
        /// The callback receives interleaved float32 stereo under the left stream index.</summary>
        public ValueTask SelectStereoAudioAsync(int leftStreamIndex, int rightStreamIndex, CancellationToken cancellationToken = default) =>
            SelectAudioAsync(leftStreamIndex, rightStreamIndex, cancellationToken);

        private async ValueTask SelectAudioAsync(int? streamIndex, int? rightIndex, CancellationToken cancellationToken)
        {
            Enter();
            try
            {
                RequireActive();
                cancellationToken.ThrowIfCancellationRequested();
                if (audio?.Stream.StreamIndex == streamIndex && audio?.RightStream?.StreamIndex == rightIndex) { return; }
                if (!container.CanReadPacketsAt) { throw new NotSupportedException("Audio switching requires an indexed reader."); }
                if (streamIndex is null && video is null) { throw new InvalidOperationException("Cannot mute the only playback track."); }
                IPlaybackAudio? replacement = null;
                try
                {
                    if (streamIndex is int index)
                    {
                        EncodedStreamInfo stream = MediaEngine.SelectPlaybackStream(container, MediaKind.Audio, index)!;
                        replacement = engine.OpenPlaybackAudio(container, stream, rightIndex, budget, cancellationToken);
                        if (!replacement.CanSeek) { throw new NotSupportedException("The selected audio stream cannot seek."); }
                    }
                    if (Origin is null)
                    {
                        faulted = true;
                        await PrepareAsync(cancellationToken).ConfigureAwait(false);
                        faulted = false;
                    }
                    if (replacement is not null && Origin is MediaTimestamp origin)
                    {
                        MediaTimestamp target = PlaybackClock.Add(origin, new MediaDuration(Position.Ticks, TimeBase.TimeSpanTicks));
                        await replacement.SeekAsync(target, cancellationToken).ConfigureAwait(false);
                        if (rightIndex.HasValue)
                        {
                            await replacement.PrepareAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }
                    faulted = true;
                    audio?.Dispose();
                    audio = replacement;
                    replacement = null;
                    Duration = (video?.EndKnown ?? true) && (audio?.EndKnown ?? true) ? GetDuration() : null;
                    HasEnded = Duration is TimeSpan length && Position >= length;
                    faulted = false;
                }
                finally { replacement?.Dispose(); }
            }
            finally { Exit(); }
        }

        private async ValueTask PrepareAsync(CancellationToken token)
        {
            if (video is not null) { await video.PrepareAsync(token).ConfigureAwait(false); }
            if (audio is not null) { await audio.PrepareAsync(token).ConfigureAwait(false); }
            Origin ??= PlaybackClock.Earliest(video?.Start, audio?.Start);
        }

        private TimeSpan GetDuration()
        {
            if (Origin is not MediaTimestamp origin) { return TimeSpan.Zero; }
            MediaTimestamp end = origin;
            if (audio?.End is MediaTimestamp a && a.CompareTo(end) > 0) { end = a; }
            if (video?.End is MediaTimestamp v && v.CompareTo(end) > 0) { end = v; }
            return PlaybackClock.At(end) - PlaybackClock.At(origin);
        }

        public async ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    await MediaResourceCleanup.DisposeAllAsync(new IDisposable?[] { audio, video }.OfType<IDisposable>(), container).ConfigureAwait(false);
                }
            }
            finally { Exit(); }
            GC.SuppressFinalize(this);
        }

        private void RequireActive()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted) { throw new InvalidOperationException("The playback session has failed and must be disposed."); }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent playback operations are not supported.");
            }
        }

        private void Exit() => Volatile.Write(ref busy, 0);
    }
}
