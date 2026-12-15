// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Codecs.Mp2;
using Mediana.Codecs.Mpeg2;
using Mediana.Codecs.Pcm;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana.Tests
{
    public class SequentialPlaybackTests
    {
        private static MediaEngine Progressive { get; } = new MediaEngineBuilder()
            .AddContainer(new MpegPsReaderFactory(MpegSystemsReadMode.Progressive))
            .AddVideoDecoder(new Mpeg1DecoderFactory())
            .AddVideoDecoder(new Mpeg2DecoderFactory())
            .AddAudioDecoder(new Mp2DecoderFactory()).Build();

        [Theory]
        [InlineData(1)]
        [InlineData(4096)]
        public async Task BothClocksStartBeforeEofAndMatchEveryIndexedFrame(int chunk)
        {
            byte[] bytes = await ProgramAsync();
            await using TrackingRandomAccessSource file = new(bytes);
            await using PlaybackSession reference = await PlaybackTestData.Engine.OpenPlaybackAsync(file);
            await using ShortReadSource input = new(bytes, chunk);
            await using PlaybackSession session = await Progressive.OpenPlaybackAsync(input);
            Assert.False(session.CanSeek);
            Assert.Null(session.Duration);
            Assert.False(session.CanRewind);
            Assert.Throws<NotSupportedException>(() => session.Loop = true);
            await Assert.ThrowsAsync<NotSupportedException>(() => session.SelectVideoStreamAsync(null).AsTask());
            List<(TimeSpan Time, int Track, string Digest)> actual = [];
            List<(TimeSpan Time, int Track, string Digest)> expected = [];
            await session.AdvanceAsync(TimeSpan.FromMilliseconds(50), (frame, _) => Record(frame, actual));
            Assert.InRange(input.Position, 1, bytes.Length - 1);
            Assert.Contains(actual, item => item.Track == 0);
            Assert.Contains(actual, item => item.Track == 1);
            await session.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) => Record(frame, actual));
            await reference.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) => Record(frame, expected));
            Assert.Equal(30 + 46, expected.Count);
            Assert.Equal(expected, actual);
            Assert.True(session.HasEnded);
            Assert.Equal(reference.Duration, session.Duration);
            await session.DisposeAsync();
            Assert.Equal(0, session.AllocatedBufferBytes);
            Assert.False(input.IsDisposed);
        }

        [Theory]
        [InlineData("movie-two-audio.mkv", 1, 30)]
        [InlineData("movie-two-audio.mkv", 2, 30)]
        [InlineData("mpeg2-pcm.mkv", 1, 12)]
        public async Task ForwardMatroskaPreservesSelectedTrackAndDiscardsUnselectedAudio(string name, int audioIndex, int pictures)
        {
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddVideoDecoder(new H264DecoderFactory()).AddVideoDecoder(new Mpeg2DecoderFactory())
                .AddAudioDecoder(new AacDecoderFactory()).AddAudioDecoder(new PcmDecoderFactory()).Build();
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", name));
            PlaybackOptions options = new() { AudioStreamIndex = audioIndex };
            await using TrackingRandomAccessSource file = new(bytes);
            await using ShortReadSource input = new(bytes, 413);
            await using PlaybackSession reference = await engine.OpenPlaybackAsync(file, options);
            await using PlaybackSession session = await engine.OpenPlaybackAsync(input, options);
            Assert.False(session.CanSeek);
            List<(TimeSpan Time, int Track, string Digest)> actual = [];
            List<(TimeSpan Time, int Track, string Digest)> expected = [];
            await session.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) => Record(frame, actual));
            await reference.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) => Record(frame, expected));
            Assert.Equal(pictures, expected.Count(item => item.Track == 0));
            Assert.Contains(expected, item => item.Track == audioIndex);
            Assert.Equal(expected.Where(item => item.Track == audioIndex), actual.Where(item => item.Track == audioIndex));
            Assert.Equal(expected.Where(item => item.Track == 0).Select(item => item.Digest),
                actual.Where(item => item.Track == 0).Select(item => item.Digest));
            int[] storedMilliseconds = name switch
            {
                "movie-two-audio.mkv" => [0, 42, 83, 125, 167, 209, 250, 292, 334, 375, 417, 459, 501, 542, 584,
                    626, 667, 709, 751, 792, 834, 876, 918, 959, 1001, 1043, 1084, 1126, 1168, 1210],
                "mpeg2-pcm.mkv" => [0, 40, 80, 120, 160, 200, 240, 280, 320, 360, 400, 440],
                _ => throw new ArgumentOutOfRangeException(nameof(name))
            };
            Assert.Equal(storedMilliseconds.Select(ms => TimeSpan.FromMilliseconds(ms)),
                actual.Where(item => item.Track == 0).Select(item => item.Time));
            Assert.All(actual, item => Assert.True(item.Track == 0 || item.Track == audioIndex));
            Assert.Equal(actual.OrderBy(item => item.Time), actual);
            Assert.True(session.HasEnded);
            await session.DisposeAsync();
            Assert.Equal(0, session.AllocatedBufferBytes);
        }

        [Fact]
        public async Task RewindDuringDownloadReplaysBothTracksBeforeTheProducerResumes()
        {
            byte[] bytes = await ProgramAsync();
            MediaBufferAllocator pool = new(1 << 20);
            await using AppendableByteSource input = new(pool, 4096);
            input.Append(bytes.AsSpan(0, bytes.Length / 2));
            long prefixBytes = pool.AllocatedBytes;
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            await using ContainerSession container = await Progressive.OpenContainerAsync(input, pool, new(), timeout.Token);
            await using PlaybackSession player = Progressive.OpenPlayback(container);
            Assert.True(player.CanRewind);
            Assert.False(player.CanSeek);
            await Assert.ThrowsAsync<NotSupportedException>(() => player.SeekAsync(TimeSpan.FromSeconds(1)).AsTask());
            List<(TimeSpan Time, int Track, string Digest)> first = [];
            List<(TimeSpan Time, int Track, string Digest)> replay = [];
            List<(TimeSpan Time, int Track, string Digest)> expected = [];
            TimeSpan step = TimeSpan.FromMilliseconds(50);
            await player.AdvanceAsync(step, (frame, _) => Record(frame, first), timeout.Token);
            Assert.Contains(first, item => item.Track == 0);
            Assert.Contains(first, item => item.Track == 1);
            MediaTimestamp? origin = player.Origin;
            await player.RewindAsync(timeout.Token);
            Assert.Equal(TimeSpan.Zero, player.Position);
            Assert.Equal(origin, player.Origin);
            Assert.Equal(prefixBytes + player.AllocatedBufferBytes, pool.AllocatedBytes);
            await player.AdvanceAsync(step, (frame, _) => Record(frame, replay), timeout.Token);
            Assert.Equal(first, replay);
            Task drain = player.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) => Record(frame, replay), timeout.Token).AsTask();
            Assert.False(drain.IsCompleted);
            await Assert.ThrowsAsync<InvalidOperationException>(() => player.RewindAsync().AsTask());
            input.Append(bytes.AsSpan(bytes.Length / 2));
            input.Complete();
            await drain;
            Assert.True(player.HasEnded);
            await using TrackingRandomAccessSource file = new(bytes);
            await using PlaybackSession reference = await PlaybackTestData.Engine.OpenPlaybackAsync(file);
            await reference.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) => Record(frame, expected));
            Assert.Equal(expected, replay);
            Assert.Equal(reference.Duration, player.Duration);
            await player.DisposeAsync();
            Assert.Equal(input.BufferedLength, pool.AllocatedBytes);
            Assert.Equal(0, input.Position);
            await input.DisposeAsync();
            Assert.Equal(0, pool.AllocatedBytes);
        }

        [Fact]
        public async Task LoopReplaysACompletedDownloadWithTheCurrentLeadAndSelection()
        {
            byte[] bytes = await ProgramAsync();
            await using AppendableByteSource input = new();
            input.Append(bytes);
            PlaybackOptions options = new() { EnableAudio = false, Loop = true };
            await using PlaybackSession player = await Progressive.OpenPlaybackAsync(input, options);
            input.Complete();
            player.Loop = false;
            List<(TimeSpan Time, int Track, string Digest)> pass = [];
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) => Record(frame, pass));
            Assert.Equal(30, pass.Count);
            TimeSpan duration = Assert.IsType<TimeSpan>(player.Duration);
            player.Loop = true;
            player.AudioLead = TimeSpan.FromMilliseconds(5);
            await player.SeekAsync(TimeSpan.Zero);
            Assert.False(player.HasEnded);
            List<(TimeSpan Time, int Track, string Digest)> repeated = [];
            TimeSpan tail = TimeSpan.FromMilliseconds(10);
            await player.AdvanceAsync(duration + duration + tail, (frame, _) => Record(frame, repeated));
            Assert.Equal(pass.Concat(pass).Append(pass[0]), repeated);
            Assert.Equal(tail, player.Position);
            Assert.Equal(2, player.LoopCount);
            Assert.Null(player.AudioStream);
            Assert.Equal(TimeSpan.FromMilliseconds(5), player.AudioLead);
        }

        [Fact]
        public async Task ReopeningProgressiveDecodersCannotResetTheSessionFrameLimit()
        {
            await using AppendableByteSource input = new();
            input.Append(await ProgramAsync());
            input.Complete();
            await using PlaybackSession player = await Progressive.OpenPlaybackAsync(input, inputOptions: new() { MaxFrameReads = 2 });
            await player.AdvanceAsync(TimeSpan.Zero, PlaybackTestData.Unexpected);
            await player.RewindAsync();
            InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                player.AdvanceAsync(TimeSpan.Zero, PlaybackTestData.Unexpected).AsTask());
            Assert.Contains("frame reads", failure.Message);
            await player.DisposeAsync();
            Assert.Equal(0, player.AllocatedBufferBytes);
        }

        [Fact]
        public async Task ProducerCanPauseAndResumeAfterTheFirstPicture()
        {
            await using GatedByteSource source = new(await ProgramAsync()) { Length = null };
            await using PlaybackSession player = await Progressive.OpenPlaybackAsync(source,
                inputOptions: new() { BufferBudgetBytes = 1 << 20 });
            int frames = 0;
            int samples = 0;
            Task playback = player.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) =>
            {
                if (frame.Video is not null)
                {
                    frames++;
                    source.GateReads = true;
                }
                samples += frame.Audio?.SamplesPerChannel ?? 0;
                return ValueTask.CompletedTask;
            }).AsTask();
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.InRange(frames, 1, 29);
            Assert.False(playback.IsCompleted);
            source.Continue.SetResult();
            await playback.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(player.HasEnded);
            Assert.Equal(30, frames);
            Assert.Equal(46 * 1152, samples);
        }

        [Fact]
        public async Task SharedReadLimitCountsTheSinglePassIncludingOneEof()
        {
            byte[] bytes = await ProgramAsync();
            int packets = 0;
            await using (ShortReadSource input = new(bytes, 123))
            await using (ContainerSession container = await Progressive.OpenContainerAsync(input))
            {
                while (await container.ReadPacketAsync() is MediaPacket packet)
                {
                    packet.Dispose();
                    packets++;
                }
            }
            await using ShortReadSource source = new(bytes, 160);
            await using PlaybackSession player = await Progressive.OpenPlaybackAsync(source,
                inputOptions: new() { MaxPacketReads = packets + 1, MaxFrameReads = 30 + 46 + 2 });
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), (_, _) => ValueTask.CompletedTask);
            Assert.True(player.HasEnded);
            await using ShortReadSource limited = new(bytes, 160);
            await using PlaybackSession other = await Progressive.OpenPlaybackAsync(limited, inputOptions: new() { MaxPacketReads = packets });
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => other.AdvanceAsync(TimeSpan.FromSeconds(2), (_, _) => ValueTask.CompletedTask).AsTask());
            Assert.Contains("packet reads", error.Message);
            await other.DisposeAsync();
            Assert.Equal(0, other.AllocatedBufferBytes);
        }

        [Fact]
        public async Task CancelledPlaybackReleasesQueuedPacketsAndDecodedFrames()
        {
            MediaBufferAllocator pool = new(1 << 20);
            await using ShortReadSource input = new(await ProgramAsync(), 183);
            await using ContainerSession container = await Progressive.OpenContainerAsync(input, pool, new());
            Assert.Throws<NotSupportedException>(() => Progressive.OpenPlayback(container, new() { Loop = true }));
            await using PlaybackSession player = Progressive.OpenPlayback(container);
            using CancellationTokenSource stop = new();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                player.AdvanceAsync(TimeSpan.FromSeconds(2), (_, _) =>
                {
                    return new ValueTask(stop.CancelAsync());
                }, stop.Token).AsTask());
            await player.DisposeAsync();
            Assert.Equal(0, pool.AllocatedBytes);
            Assert.False(input.IsDisposed);
        }

        private static Task<byte[]> ProgramAsync() =>
            File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg"));

        private static ValueTask Record(DecodedMediaFrame frame, List<(TimeSpan Time, int Track, string Digest)> results)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            MediaTimestamp time = (frame.Video?.Timestamp ?? frame.Audio?.Timestamp)!.Value;
            if (frame.Video is VideoFrame video)
            {
                for (int plane = 0; plane < video.Planes.Count; plane++)
                {
                    for (int row = 0; row < video.Planes[plane].Height; row++)
                    {
                        hash.AppendData(video.GetRow(plane, row));
                    }
                }
            }
            if (frame.Audio is AudioFrame audio)
            {
                hash.AppendData(audio.GetPlane(0).Span);
            }
            results.Add((PlaybackTestData.ToTime(time), frame.StreamIndex, Convert.ToHexString(hash.GetHashAndReset())));
            return ValueTask.CompletedTask;
        }
    }
}
