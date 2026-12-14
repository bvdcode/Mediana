// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Pcm;
using Mediana.Containers;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Streaming.Rtsp;
using System.Net;

namespace Mediana.Tests
{
    public class LiveConnectionTests
    {
        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);
        private static readonly LiveReconnectOptions retry = new()
        {
            InitialDelay = TimeSpan.FromMilliseconds(1),
            MaxDelay = TimeSpan.FromMilliseconds(2),
            MaxRetries = 2,
            ReconnectOnEnd = false
        };

        private static MediaEngine Engine() => new MediaEngineBuilder()
            .AddVideoDecoder(new FixtureDecoderFactory()).AddAudioDecoder(new PcmDecoderFactory()).Build();

        [Fact]
        public async Task DisconnectDiscardsStaleMediaAndContinuesPendingReadsOnTheNextConnection()
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource source = new([10, 11, 12, 13, 14, 15]);
            await using ShortReadSource replacement = new([20, 21]);
            InterleavedContainer first = new(source, allocator);
            InterleavedContainer next = new(replacement, allocator);
            TaskCompletionSource stall = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource reopening = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            IOException disconnect = new("Reader disconnected.");
            first.BeforeRead = async token =>
            {
                if (first.Reads == 3)
                {
                    stall.TrySetResult();
                    await resume.Task.WaitAsync(token);
                }
                if (first.Reads == 6)
                {
                    await release.Task.WaitAsync(token);
                    throw disconnect;
                }
            };
            int attempts = 0;
            TaskCompletionSource allow = new(TaskCreationOptions.RunContinuationsAsynchronously);
            async ValueTask<IContainerReader> Open(MediaBufferAllocator memory, CancellationToken token)
            {
                Assert.Same(allocator, memory);
                if (++attempts == 1) { return first; }
                reopening.TrySetResult();
                await allow.Task.WaitAsync(token);
                return next;
            }
            await using LivePlaybackSession live = Engine().ConnectLivePlayback(Open, allocator, new() { EnableAudio = true }, retry);
            await stall.Task.WaitAsync(timeout);
            using VideoFrame retained = Assert.IsType<VideoFrame>(await live.ReadLatestAsync().AsTask().WaitAsync(timeout));
            Assert.Equal(LiveConnectionState.Playing, live.State);
            resume.SetResult();
            using CancellationTokenSource deadline = new(timeout);
            while (live.Statistics.DecodedFrames < 2 || live.Statistics.DecodedAudioBlocks < 3)
            {
                await Task.Delay(1, deadline.Token);
            }
            release.SetResult();
            await reopening.Task.WaitAsync(timeout);
            Assert.True(first.IsDisposed);
            Assert.Equal(LiveConnectionState.Reconnecting, live.State);
            Assert.Same(disconnect, live.LastError);
            Assert.Null(live.TakeLatest());
            Assert.Null(live.TakeAudio());
            Task<VideoFrame?> image = live.ReadLatestAsync(deadline.Token).AsTask();
            Task<AudioFrame?> sound = live.ReadAudioAsync(deadline.Token).AsTask();
            Assert.False(image.IsCompleted);
            Assert.False(sound.IsCompleted);
            allow.SetResult();
            using (VideoFrame result = Assert.IsType<VideoFrame>(await image))
            using (AudioFrame block = Assert.IsType<AudioFrame>(await sound))
            {
                Assert.Equal(20, result.Data.Span[0]);
                Assert.Equal(21, block.GetPlane(0).Span[0]);
            }
            await live.Completion.WaitAsync(timeout);
            Assert.Equal(LiveConnectionState.Ended, live.State);
            Assert.Equal(1, live.Reconnects);
            Assert.Equal(2, attempts);
            Assert.True(next.IsDisposed);
            Assert.Same(disconnect, live.LastError);
            Assert.Equal(new LivePlaybackStatistics(4, 0, 0, 3, 1, 2, 4, 4, 3, 1), live.Statistics);
            await live.DisposeAsync();
            Assert.Equal(10, retained.Data.Span[0]);
            retained.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(401, 1)]
        [InlineData(403, 1)]
        [InlineData(404, 1)]
        [InlineData(503, 3)]
        [InlineData(504, 3)]
        public async Task RetryClassificationUsesTheProtocolStatus(int status, int count)
        {
            foreach (Exception failure in new Exception[]
            {
                new RtspRequestException("DESCRIBE", status),
                new HttpRequestException("HTTP error", null, (HttpStatusCode)status)
            })
            {
                int attempts = 0;
                await using LivePlaybackSession live = Engine().ConnectLivePlayback((_, _) =>
                {
                    attempts++;
                    return ValueTask.FromException<IContainerReader>(failure);
                }, new(4096), reconnect: retry);
                Assert.Same(failure, await Record.ExceptionAsync(() => live.Completion.WaitAsync(timeout)));
                Assert.Same(failure, live.LastError);
                Assert.Same(failure, await Record.ExceptionAsync(async () => await live.ReadLatestAsync()));
                Assert.Equal(LiveConnectionState.Failed, live.State);
                Assert.Equal(count, attempts);
                Assert.Equal(0, live.Reconnects);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task OpeningAndReadingDeadlinesAreIndependentOfSessionCancellation(bool openTimeout)
        {
            int attempts = 0;
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource empty = new([]);
            await using ShortReadSource valid = new([17]);
            InterleavedContainer slow = new(empty, allocator)
            {
                BeforeRead = token => Task.Delay(Timeout.InfiniteTimeSpan, token)
            };
            async ValueTask<IContainerReader> Open(MediaBufferAllocator memory, CancellationToken token)
            {
                if (++attempts == 1)
                {
                    if (openTimeout) { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                    return slow;
                }
                return new InterleavedContainer(valid, memory);
            }
            TimeSpan delay = TimeSpan.FromMilliseconds(100);
            await using LivePlaybackSession live = Engine().ConnectLivePlayback(Open, allocator,
                reconnect: retry with { ConnectTimeout = delay, ReadTimeout = delay });
            using (VideoFrame result = Assert.IsType<VideoFrame>(await live.ReadLatestAsync().AsTask().WaitAsync(timeout)))
            {
                Assert.Equal(17, result.Data.Span[0]);
            }
            await live.Completion.WaitAsync(timeout);
            Assert.Equal(!openTimeout, slow.IsDisposed);
            Assert.Equal(2, attempts);
            Assert.IsType<TimeoutException>(live.LastError);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task DisposalCancelsPendingOpenOrRetryDelay()
        {
            foreach (bool opening in new[] { true, false })
            {
                int attempts = 0;
                TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                async ValueTask<IContainerReader> Open(MediaBufferAllocator _, CancellationToken token)
                {
                    attempts++;
                    entered.TrySetResult();
                    if (opening) { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                    throw new IOException();
                }
                await using LivePlaybackSession live = Engine().ConnectLivePlayback(Open, new(4096),
                    reconnect: new() { InitialDelay = TimeSpan.FromMinutes(1), MaxDelay = TimeSpan.FromMinutes(1) });
                await entered.Task.WaitAsync(timeout);
                using CancellationTokenSource deadline = new(timeout);
                while (!opening && live.State != LiveConnectionState.Reconnecting) { await Task.Delay(1, deadline.Token); }
                Task<VideoFrame?> pending = live.ReadLatestAsync().AsTask();
                await live.DisposeAsync().AsTask().WaitAsync(timeout);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
                Assert.Equal(1, attempts);
                Assert.Equal(LiveConnectionState.Stopped, live.State);
            }
        }
    }
}
