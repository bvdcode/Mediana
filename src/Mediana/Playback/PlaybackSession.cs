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
    public partial class PlaybackSession : IAsyncDisposable
    {
        private readonly MediaEngine engine;
        private readonly ContainerSession container;
        private readonly MediaReadBudget budget;
        private PlaybackPacketRouter? router;
        private PlaybackVideoTrack? video;
        private IPlaybackAudio? audio;
        private bool disposed;
        private bool faulted;
        private int busy;

        internal PlaybackSession(MediaEngine engine, ContainerSession container, PlaybackOptions options, CancellationToken token)
        {
            this.engine = engine;
            this.container = container;
            budget = new(container.Options.MaxPacketReads, container.Options.MaxFrameReads);
            (video, audio, router) = engine.OpenPlaybackTracks(container, options, budget, token);
            try
            {
                Loop = options.Loop;
                AudioLead = options.AudioLead;
                if ((video is null || video.Start.HasValue) && (audio is null || audio.Start.HasValue))
                {
                    Origin = PlaybackClock.Earliest(video?.Start, audio?.Start);
                    Duration = GetDuration(AudioLead);
                }
            }
            catch (Exception error)
            {
                MediaResourceCleanup.DisposeAll(DetachTracks(), error);
                throw;
            }
        }

        public IReadOnlyList<EncodedStreamInfo> Streams => container.Streams;
        public EncodedStreamInfo? VideoStream => video?.Stream;
        public EncodedStreamInfo? AudioStream => audio?.Stream;
        /// <summary>Source of the right stereo channel when two mono streams are paired.</summary>
        public EncodedStreamInfo? RightAudioStream => audio?.RightStream;
        public bool CanSeek => (video?.CanSeek ?? true) && (audio?.CanSeek ?? true);
        /// <summary>Can return to the start, including when a progressive reader has no time index.</summary>
        public bool CanRewind => CanSeek || container.CanRewind;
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
            TimeSpan origin = Origin is MediaTimestamp time ? PlaybackClock.At(time) : TimeSpan.Zero;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                TimeSpan? videoDue = video?.Next - origin;
                TimeSpan? audioDue = audio?.Next - origin - AudioLead;
                if (videoDue is null && audioDue is null)
                {
                    TimeSpan? restartedTarget = await AdvancePastDurationAsync(target, token).ConfigureAwait(false);
                    if (restartedTarget is not TimeSpan nextTarget)
                    {
                        return;
                    }
                    target = nextTarget;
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

        private async ValueTask<TimeSpan?> AdvancePastDurationAsync(TimeSpan target, CancellationToken token)
        {
            Duration = GetDuration(AudioLead);
            if (target < Duration.Value)
            {
                Position = target;
                return null;
            }
            if (!Loop || Duration.Value == TimeSpan.Zero)
            {
                Position = Duration.Value;
                HasEnded = true;
                return null;
            }
            TimeSpan restartedTarget = target - Duration.Value;
            await RewindCoreAsync(token).ConfigureAwait(false);
            LoopCount = checked(LoopCount + 1);
            await PrepareAsync(token).ConfigureAwait(false);
            if (video?.Next is null && audio?.Next is null)
            {
                throw new InvalidDataException("No frames are available after restarting playback.");
            }
            return restartedTarget;
        }

        private async ValueTask PrepareAsync(CancellationToken token)
        {
            if (video is not null) { await video.PrepareAsync(token).ConfigureAwait(false); }
            if (audio is not null) { await audio.PrepareAsync(token).ConfigureAwait(false); }
            Origin ??= PlaybackClock.Earliest(video?.Start, audio?.Start);
        }

        private IEnumerable<IDisposable> DetachTracks()
        {
            IDisposable?[] tracks = [audio, video, router];
            audio = null;
            video = null;
            router = null;
            return tracks.OfType<IDisposable>();
        }

        public async ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    await MediaResourceCleanup.DisposeAllAsync(DetachTracks(), container).ConfigureAwait(false);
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
