// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Video;
using Mediana.Execution;

namespace Mediana
{
    /// <summary>Live, unclocked playback. One consumer per track. The caller owns each returned frame,
    /// including after the session ends. Disposing the session stops input and releases all untaken output.</summary>
    public class LivePlaybackSession : IAsyncDisposable
    {
        private readonly ContainerSession owner;
        private readonly LivePlaybackTrack<VideoFrame>? video;
        private readonly LivePlaybackTrack<AudioFrame>? audio;
        private readonly CancellationTokenSource lifetime = new();
        private readonly MediaReadBudget budget;
        private int disposed;

        internal LivePlaybackSession(ContainerSession owner, LivePlaybackTrack<VideoFrame>? video, LivePlaybackTrack<AudioFrame>? audio)
        {
            this.owner = owner;
            this.video = video;
            this.audio = audio;
            budget = new(maximumFrames: owner.Options.MaxFrameReads);
            Completion = Task.Run(RunAsync);
        }

        public EncodedStreamInfo? VideoStream => video?.Stream;
        public EncodedStreamInfo? AudioStream => audio?.Stream;
        public long AllocatedBufferBytes => owner.AllocatedBufferBytes;

        /// <summary>Completes after input and decoder drain. Reports read and decoding errors even when using polling.</summary>
        public Task Completion { get; }

        public LivePlaybackStatistics Statistics => new(
            video?.Input.Received ?? 0, video?.Input.Skipped ?? 0, video?.Input.Restarts ?? 0,
            video?.Output.Decoded ?? 0, video?.Output.Dropped ?? 0, video?.Output.Taken ?? 0,
            audio?.Input.Received ?? 0, audio?.Output.Decoded ?? 0, audio?.Output.Dropped ?? 0, audio?.Output.Taken ?? 0);

        /// <summary>Takes the newest pending picture, or null if none is waiting.</summary>
        public VideoFrame? TakeLatest()
        {
            CheckActive();
            return video?.Output.Take();
        }

        /// <summary>Takes the oldest pending PCM block, or null if none is waiting.</summary>
        public AudioFrame? TakeAudio()
        {
            CheckActive();
            return audio?.Output.Take();
        }

        /// <summary>Waits for a picture, returns null at EOF or for a disabled track. Cancellation only stops this wait.</summary>
        public ValueTask<VideoFrame?> ReadLatestAsync(CancellationToken cancellationToken = default)
        {
            CheckActive();
            return video?.Output.ReadAsync(Completion, cancellationToken) ?? default;
        }

        /// <summary>Waits for PCM, returns null at EOF or for a disabled track. Cancellation only stops this wait.</summary>
        public ValueTask<AudioFrame?> ReadAudioAsync(CancellationToken cancellationToken = default)
        {
            CheckActive();
            return audio?.Output.ReadAsync(Completion, cancellationToken) ?? default;
        }

        private void CheckActive() => ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);

        private async Task RunAsync()
        {
            try
            {
                Task pictures = video is null ? Task.CompletedTask : GuardAsync(() => video.DecodeAsync(budget, lifetime.Token));
                Task sound = audio is null ? Task.CompletedTask : GuardAsync(() => audio.DecodeAsync(budget, lifetime.Token));
                await Task.WhenAll(pictures, sound, GuardAsync(DistributeAsync)).ConfigureAwait(false);
            }
            finally
            {
                video?.Output.Finish();
                audio?.Output.Finish();
            }
        }

        private async Task GuardAsync(Func<Task> run)
        {
            try { await run().ConfigureAwait(false); }
            catch (Exception error)
            {
                try { await lifetime.CancelAsync().ConfigureAwait(false); }
                catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
                throw;
            }
        }

        private async Task DistributeAsync()
        {
            CancellationToken token = lifetime.Token;
            while (await owner.ReadPacketAsync(token).ConfigureAwait(false) is MediaPacket packet)
            {
                bool transferred = false;
                try
                {
                    LivePacketReader? target = null;
                    if (packet.StreamIndex == video?.Stream.StreamIndex) { target = video.Input; }
                    else if (packet.StreamIndex == audio?.Stream.StreamIndex) { target = audio.Input; }
                    if (target is null) { continue; }
                    await target.WriteAsync(packet, token).ConfigureAwait(false);
                    transferred = true;
                }
                finally
                {
                    if (!transferred) { packet.Dispose(); }
                }
            }
            video?.Input.Complete();
            audio?.Input.Complete();
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) { return; }
            Exception? cancellationError = null;
            try { await lifetime.CancelAsync().ConfigureAwait(false); }
            catch (Exception error) { cancellationError = error; }
            await Completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await MediaResourceCleanup.DisposeAllAsync(new IDisposable?[] { video, audio, lifetime }.OfType<IDisposable>(),
                owner, cancellationError).ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }
    }
}
