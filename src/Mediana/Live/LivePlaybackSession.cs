// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Execution;

namespace Mediana
{
    /// <summary>Live, unclocked playback. One consumer per track. The caller owns each returned frame,
    /// including after the session ends. Disposing the session stops input and releases all untaken output.</summary>
    public class LivePlaybackSession : IAsyncDisposable
    {
        private readonly MediaBufferAllocator allocator;
        private readonly LivePlaybackRun? ownedRun;
        private readonly CancellationTokenSource lifetime = new();
        private readonly Lock gate = new();
        private LivePlaybackRun? current;
        private LiveConnectionState state;
        private Exception? lastError;
        private long videoPackets;
        private long audioPackets;
        private long skipped;
        private long restarts;
        private long connections;
        private long startCount;
        private int disposed;

        internal LivePlaybackSession(MediaBufferAllocator allocator, MediaReadBudget budget, LivePlaybackRun run)
        {
            this.allocator = allocator;
            ownedRun = run;
            Select(run);
            Completion = Task.Run(() => ReceiveAsync(() => run.RunAsync(this, budget, lifetime.Token)));
        }

        internal LivePlaybackSession(MediaBufferAllocator allocator, MediaReadBudget budget, LiveConnection connection,
            LivePlaybackOptions options)
        {
            this.allocator = allocator;
            Pictures.SetAvailable(options.EnableVideo);
            Sound.SetAvailable(options.EnableAudio);
            Completion = Task.Run(() => ReceiveAsync(() => connection.ReceiveAsync(this, budget, lifetime.Token)));
        }

        internal LiveFrameQueue<VideoFrame> Pictures { get; } = new();
        internal LiveFrameQueue<AudioFrame> Sound { get; } = new();
        internal long Decoded => Pictures.Decoded + Sound.Decoded;
        public EncodedStreamInfo? VideoStream { get { lock (gate) { return current?.VideoStream; } } }
        public EncodedStreamInfo? AudioStream { get { lock (gate) { return current?.AudioStream; } } }
        public long AllocatedBufferBytes => allocator.AllocatedBytes;

        /// <summary>Number of successfully opened replacement readers.</summary>
        public long Reconnects { get { lock (gate) { return Math.Max(0, connections - 1); } } }

        /// <summary>Last connection or playback error. Retained across successful reconnection.</summary>
        public Exception? LastError { get { lock (gate) { return lastError; } } }

        public LiveConnectionState State
        {
            get
            {
                lock (gate)
                {
                    if (disposed != 0) { return LiveConnectionState.Stopped; }
                    if (state == LiveConnectionState.Connecting && current is not null && Decoded > startCount)
                    {
                        return LiveConnectionState.Playing;
                    }
                    return state;
                }
            }
        }

        /// <summary>Completes after input and decoder drain. Reports terminal errors even when using polling.</summary>
        public Task Completion { get; }

        public LivePlaybackStatistics Statistics
        {
            get
            {
                lock (gate)
                {
                    LivePacketReader? video = current?.VideoInput;
                    return new(videoPackets + (video?.Received ?? 0), skipped + (video?.Skipped ?? 0),
                        restarts + (video?.Restarts ?? 0), Pictures.Decoded, Pictures.Dropped, Pictures.Taken,
                        audioPackets + (current?.AudioInput?.Received ?? 0), Sound.Decoded, Sound.Dropped, Sound.Taken);
                }
            }
        }

        /// <summary>Takes the newest pending picture, or null if none is waiting.</summary>
        public VideoFrame? TakeLatest()
        {
            CheckActive();
            return Pictures.Take();
        }

        /// <summary>Takes the oldest pending PCM block, or null if none is waiting.</summary>
        public AudioFrame? TakeAudio()
        {
            CheckActive();
            return Sound.Take();
        }

        /// <summary>Waits for a picture, returns null at EOF or for a disabled track. Cancellation only stops this wait.</summary>
        public ValueTask<VideoFrame?> ReadLatestAsync(CancellationToken cancellationToken = default)
        {
            CheckActive();
            return Pictures.ReadAsync(Completion, cancellationToken);
        }

        /// <summary>Waits for PCM, returns null at EOF or for a disabled track. Cancellation only stops this wait.</summary>
        public ValueTask<AudioFrame?> ReadAudioAsync(CancellationToken cancellationToken = default)
        {
            CheckActive();
            return Sound.ReadAsync(Completion, cancellationToken);
        }

        private void CheckActive() => ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);

        private async Task ReceiveAsync(Func<Task> play)
        {
            try
            {
                await play().ConfigureAwait(false);
                lock (gate) { state = LiveConnectionState.Ended; }
            }
            catch (Exception error)
            {
                lock (gate)
                {
                    if (!lifetime.IsCancellationRequested)
                    {
                        state = LiveConnectionState.Failed;
                        lastError = error;
                    }
                }
                throw;
            }
            finally
            {
                Pictures.Finish();
                Sound.Finish();
            }
        }

        private void Select(LivePlaybackRun run)
        {
            lock (gate)
            {
                connections++;
                current = run;
                startCount = Decoded;
                state = LiveConnectionState.Connecting;
            }
            Pictures.SetAvailable(run.VideoStream is not null);
            Sound.SetAvailable(run.AudioStream is not null);
        }

        internal async Task PlayAsync(LivePlaybackRun run, MediaReadBudget budget, CancellationToken token)
        {
            Exception? failure = null;
            try
            {
                Select(run);
                await run.RunAsync(this, budget, token).ConfigureAwait(false);
            }
            catch (Exception error) { failure = error; }
            await MediaResourceCleanup.DisposeAllAsync([], run, failure).ConfigureAwait(false);
        }

        internal void Disconnect(Exception failure)
        {
            Pictures.DiscardPending();
            Sound.DiscardPending();
            lock (gate)
            {
                videoPackets += current?.VideoInput?.Received ?? 0;
                audioPackets += current?.AudioInput?.Received ?? 0;
                skipped += current?.VideoInput?.Skipped ?? 0;
                restarts += current?.VideoInput?.Restarts ?? 0;
                lastError = failure;
                current = null;
                state = LiveConnectionState.Reconnecting;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) { return; }
            Exception? failure = null;
            try { await lifetime.CancelAsync().ConfigureAwait(false); }
            catch (Exception error) { failure = error; }
            await Completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (ownedRun is null)
            {
                MediaResourceCleanup.DisposeAll([Pictures, Sound, lifetime], failure);
            }
            else
            {
                await MediaResourceCleanup.DisposeAllAsync([Pictures, Sound, lifetime], ownedRun, failure).ConfigureAwait(false);
            }
            GC.SuppressFinalize(this);
        }
    }
}
