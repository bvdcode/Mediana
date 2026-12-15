// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Pcm;
using Mediana.Core.Audio;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class LiveAudioPlaybackTests
    {
        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(15);
        private static readonly LivePlaybackOptions audioOnly = new() { EnableVideo = false, EnableAudio = true };

        [Fact]
        public async Task FrameBudgetStopsAudioAtTheLastRequestedPacket()
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource source = new([10, 11, 12, 13, 14, 15]);
            InterleavedContainer reader = new(source, allocator);
            await using LivePlaybackSession live = Engine().OpenLivePlayback(reader, allocator, audioOnly, new() { MaxFrameReads = 1 });

            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => live.Completion.WaitAsync(timeout));
            Assert.Contains("frame reads", error.Message);
            Assert.Equal(2, reader.Reads);
            Assert.Equal(1, live.Statistics.AudioPackets);
            Assert.Equal(0, live.Statistics.VideoPackets);
            using (AudioFrame frame = Assert.IsType<AudioFrame>(live.TakeAudio()))
            {
                Assert.Equal(11, frame.GetPlane(0).Span[0]);
            }
            Assert.Same(error, await Record.ExceptionAsync(async () => await live.ReadAudioAsync()));
            await live.DisposeAsync();
            Assert.True(reader.IsDisposed);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task SourceFailurePreservesAllPreviouslyDecodedBlocksAndTheirTimestamps()
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource source = new([10, 11, 12, 13]);
            InterleavedContainer reader = new(source, allocator);
            IOException failure = new("Stream closed");
            reader.BeforeRead = _ => reader.Reads == 4 ? Task.FromException(failure) : Task.CompletedTask;
            await using LivePlaybackSession live = Engine().OpenLivePlayback(reader, allocator, audioOnly);

            Assert.Same(failure, await Record.ExceptionAsync(() => live.Completion.WaitAsync(timeout)));
            Assert.Same(failure, live.LastError);
            for (int index = 0; index < 2; index++)
            {
                using AudioFrame frame = Assert.IsType<AudioFrame>(await live.ReadAudioAsync());
                Assert.Equal(index, frame.Timestamp!.Value.Value);
                Assert.Equal(11 + index * 2, frame.GetPlane(0).Span[0]);
            }
            Assert.Same(failure, await Record.ExceptionAsync(async () => await live.ReadAudioAsync()));
            Assert.Equal(new LivePlaybackStatistics(0, 0, 0, 0, 0, 0, 2, 2, 0, 2), live.Statistics);
            await live.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task DisposalCancelsAnAudioReadAndReleasesTheReader()
        {
            MediaBufferAllocator allocator = new(4096);
            await using ShortReadSource source = new([]);
            InterleavedContainer reader = new(source, allocator);
            TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
            reader.BeforeRead = token =>
            {
                reading.SetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, token);
            };
            await using LivePlaybackSession live = Engine().OpenLivePlayback(reader, allocator, audioOnly);
            await reading.Task.WaitAsync(timeout);
            Task<AudioFrame?> pending = live.ReadAudioAsync().AsTask();
            await live.DisposeAsync().AsTask().WaitAsync(timeout);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.True(reader.IsDisposed);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static MediaEngine Engine() => new MediaEngineBuilder().AddAudioDecoder(new PcmDecoderFactory()).Build();
    }
}
