// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;
using Mediana.Containers;
using Mediana.Core.Memory;
using Mediana.Streaming.Http;

namespace Mediana.Tests
{
    public class LiveConnectionFailureTests
    {
        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ReopeningCannotRenewCumulativeReadBudgets(bool packets)
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource first = new([8]);
            await using ShortReadSource second = new([9]);
            int opens = 0;
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new FixtureDecoderFactory()).Build();
            MediaOpenOptions input = packets ? new() { MaxPacketReads = 2 } : new() { MaxFrameReads = 2 };
            await using LivePlaybackSession live = engine.ConnectLivePlayback((memory, _) =>
                ValueTask.FromResult<IContainerReader>(new InterleavedContainer(++opens == 1 ? first : second, memory)),
                allocator, reconnect: new() { InitialDelay = TimeSpan.FromMilliseconds(1) }, inputOptions: input);
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => live.Completion.WaitAsync(timeout));
            Assert.Contains(packets ? "packet reads" : "frame reads", error.Message);
            Assert.Equal(2, opens);
            Assert.Equal(1, live.Reconnects);
            Assert.Equal(1, live.Statistics.DroppedFrames);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task RetryPredicateCannotHideCodecFailures()
        {
            MediaBufferAllocator allocator = new(65536);
            await using MemoryStream body = new("--image\r\nContent-Type: image/jpeg\r\n\r\ntruncated\r\n--image--\r\n"u8.ToArray());
            int opens = 0;
            int retries = 0;
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new MjpegDecoderFactory()).Build();
            await using LivePlaybackSession live = engine.ConnectLivePlayback((memory, _) =>
            {
                opens++;
                return ValueTask.FromResult<IContainerReader>(MjpegHttpReader.Open(body, "multipart/x-mixed-replace; boundary=image", memory));
            }, allocator, reconnect: new() { MaxRetries = 1, ShouldRetry = _ => { retries++; return true; } });
            await Assert.ThrowsAsync<InvalidDataException>(() => live.Completion.WaitAsync(timeout));
            Assert.Equal(1, opens);
            Assert.Equal(0, retries);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task SetupFailureReleasesReaderWithoutRetrying()
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource empty = new([]);
            InterleavedContainer input = new(empty, allocator);
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new FixtureDecoderFactory()).Build();
            await using LivePlaybackSession live = engine.ConnectLivePlayback((_, _) => ValueTask.FromResult<IContainerReader>(input),
                allocator, new() { VideoStreamIndex = 7 }, new() { ShouldRetry = _ => throw new InvalidOperationException() });
            await Assert.ThrowsAsync<ArgumentException>(() => live.Completion.WaitAsync(timeout));
            Assert.True(input.IsDisposed);
            Assert.Equal(0, input.Reads);
        }
    }
}
