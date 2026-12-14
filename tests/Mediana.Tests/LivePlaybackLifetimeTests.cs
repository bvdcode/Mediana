// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;
using Mediana.Codecs.Pcm;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Streaming.Http;

namespace Mediana.Tests
{
    public class LivePlaybackLifetimeTests
    {
        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(15);

        [Fact]
        public async Task CancelledWaitDoesNotInterruptReceptionAndDisposalInterruptsStalledRead()
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource source = new([10, 11]);
            InterleavedContainer reader = new(source, allocator);
            TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource send = new(TaskCreationOptions.RunContinuationsAsynchronously);
            reader.BeforeRead = async token =>
            {
                reading.TrySetResult();
                if (reader.Reads == 2) { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                await send.Task.WaitAsync(token);
            };
            await using LivePlaybackSession live = CreateEngine().OpenLivePlayback(reader, allocator, new() { EnableAudio = true });
            await reading.Task.WaitAsync(timeout);
            using CancellationTokenSource wait = new();
            Task<VideoFrame?> picture = live.ReadLatestAsync(wait.Token).AsTask();
            await wait.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => picture);
            Assert.False(live.Completion.IsCompleted);
            Task<AudioFrame?> sound = live.ReadAudioAsync().AsTask();
            send.SetResult();
            using (AudioFrame frame = Assert.IsType<AudioFrame>(await sound.WaitAsync(timeout)))
            {
                Assert.Equal(11, frame.GetPlane(0).Span[0]);
            }
            Task<VideoFrame?> pending = live.ReadLatestAsync().AsTask();
            await live.DisposeAsync().AsTask().WaitAsync(timeout);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.True(reader.IsDisposed);
            await live.DisposeAsync();
            Assert.Throws<ObjectDisposedException>(() => live.TakeLatest());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task SharedBudgetsIncludeSkippedInputAndUntakenOutput(bool packetLimit)
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource source = new([10, 11, 12, 13, 14, 15]);
            InterleavedContainer reader = new(source, allocator);
            MediaOpenOptions limits = packetLimit ? new() { MaxPacketReads = 5 } : new() { MaxFrameReads = 4 };
            await using LivePlaybackSession live = CreateEngine().OpenLivePlayback(reader, allocator, new() { EnableAudio = !packetLimit }, limits);
            InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() => live.Completion.WaitAsync(timeout));
            Assert.Contains(packetLimit ? "packet reads" : "frame reads", failure.Message);
            if (packetLimit) { Assert.Equal(5, reader.Reads); }
            await live.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ReadErrorsReachBothConsumersAndPollingClients()
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource source = new([]);
            IOException failure = new("Input disconnected");
            InterleavedContainer reader = new(source, allocator) { BeforeRead = _ => Task.FromException(failure) };
            await using LivePlaybackSession live = CreateEngine().OpenLivePlayback(reader, allocator, new() { EnableAudio = true });
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => live.Completion.WaitAsync(timeout)));
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(async () => await live.ReadLatestAsync()));
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(async () => await live.ReadAudioAsync()));
            await live.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task InvalidPictureFaultsTheSessionWithoutLeakingTheReaderWindow()
        {
            MediaBufferAllocator allocator = new(65536);
            await using MemoryStream body = new("--image\r\nContent-Type: image/jpeg\r\n\r\ntruncated\r\n--image--\r\n"u8.ToArray());
            MjpegHttpReader reader = MjpegHttpReader.Open(body, "multipart/x-mixed-replace; boundary=image", allocator);
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new MjpegDecoderFactory()).Build();
            await using LivePlaybackSession live = engine.OpenLivePlayback(reader, allocator);
            await Assert.ThrowsAsync<InvalidDataException>(() => live.Completion.WaitAsync(timeout));
            await live.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task FailedSelectionAndUnverifiableRecoveryLeaveReaderUntouched()
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource source = new([4, 5]);
            InterleavedContainer reader = new(source, allocator);
            FixtureDecoderFactory video = new();
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(video).Build();
            Assert.Throws<ArgumentException>(() => engine.OpenLivePlayback(reader, allocator, new() { VideoStreamIndex = 7 }));
            Assert.Throws<NotSupportedException>(() => engine.OpenLivePlayback(reader, allocator, new() { EnableAudio = true }));
            Assert.True(video.LastDecoder!.IsDisposed);
            Assert.Throws<NotSupportedException>(() => engine.OpenLivePlayback(reader, allocator, new() { MaxVideoLag = TimeSpan.FromSeconds(1) }));
            Assert.True(video.LastDecoder.IsDisposed);
            Assert.False(reader.IsDisposed);
            Assert.Equal(0, reader.Reads);
            await using LivePlaybackSession live = CreateEngine().OpenLivePlayback(reader, allocator, new() { EnableVideo = false, EnableAudio = true });
            Assert.Null(await live.ReadLatestAsync());
            using (AudioFrame frame = Assert.IsType<AudioFrame>(await live.ReadAudioAsync()))
            {
                Assert.Equal(5, frame.GetPlane(0).Span[0]);
            }
            await live.Completion.WaitAsync(timeout);
            await live.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static MediaEngine CreateEngine() => new MediaEngineBuilder()
            .AddAudioDecoder(new PcmDecoderFactory()).AddVideoDecoder(new FixtureDecoderFactory()).Build();
    }
}
