// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Video;
using Mediana.Execution;

namespace Mediana
{
    /// <summary>One reader and its decoders, owned until playback stops.</summary>
    internal class LivePlaybackRun(ContainerSession owner, LivePlaybackTrack<VideoFrame>? video,
        LivePlaybackTrack<AudioFrame>? audio, TimeSpan? readTimeout) : IAsyncDisposable
    {
        private readonly CancellationTokenSource lifetime = new();

        public EncodedStreamInfo? VideoStream => video?.Stream;
        public EncodedStreamInfo? AudioStream => audio?.Stream;
        public long VideoPackets => video?.Input.Received ?? 0;
        public long AudioPackets => audio?.Input.Received ?? 0;
        public long SkippedVideoPackets => video?.Queue?.Skipped ?? 0;
        public long VideoRestarts => video?.Queue?.Restarts ?? 0;
        public Exception? ReadFailure { get; private set; }

        public Task RunAsync(LivePlaybackSession session, MediaReadBudget budget, CancellationToken token)
        {
            if (audio is { Input: LiveDirectInput })
            {
                return audio.DecodeAsync(session.Sound, budget, token);
            }
            return RunQueuedAsync(session, budget, token);
        }

        private async Task RunQueuedAsync(LivePlaybackSession session, MediaReadBudget budget, CancellationToken token)
        {
            using CancellationTokenRegistration cancel = token.Register(static state => ((CancellationTokenSource)state!).Cancel(), lifetime);
            Task pictures = video is null ? Task.CompletedTask :
                GuardAsync(() => video.DecodeAsync(session.Pictures, budget, lifetime.Token));
            Task sound = audio is null ? Task.CompletedTask :
                GuardAsync(() => audio.DecodeAsync(session.Sound, budget, lifetime.Token));
            await Task.WhenAll(pictures, sound, GuardAsync(() => DistributeAsync(budget))).ConfigureAwait(false);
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

        private async Task DistributeAsync(MediaReadBudget budget)
        {
            CancellationToken token = lifetime.Token;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                budget.CountPacketRead();
                MediaPacket? packet;
                try { packet = await ReadPacketAsync(token).ConfigureAwait(false); }
                catch (Exception error)
                {
                    ReadFailure = error;
                    throw;
                }
                if (packet is null) { break; }
                bool transferred = false;
                try
                {
                    LivePacketQueue? target = null;
                    if (packet.StreamIndex == video?.Stream.StreamIndex) { target = video.Queue; }
                    else if (packet.StreamIndex == audio?.Stream.StreamIndex) { target = audio.Queue; }
                    if (target is null) { continue; }
                    await target.WriteAsync(packet, token).ConfigureAwait(false);
                    transferred = true;
                }
                finally
                {
                    if (!transferred) { packet.Dispose(); }
                }
            }
            video?.Queue?.Complete();
            audio?.Queue?.Complete();
        }

        private async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken token)
        {
            if (readTimeout is not TimeSpan duration) { return await owner.ReadPacketAsync(token).ConfigureAwait(false); }
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(duration);
            try { return await owner.ReadPacketAsync(deadline.Token).ConfigureAwait(false); }
            catch (OperationCanceledException error) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                throw new TimeoutException("Timed out waiting for a live media packet.", error);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await MediaResourceCleanup.DisposeAllAsync(new IDisposable?[] { video, audio, lifetime }.OfType<IDisposable>(),
                owner).ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }
    }
}
