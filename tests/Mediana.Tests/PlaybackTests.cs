// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Codecs.Mp2;
using Mediana.Codecs.Mpeg2;
using Mediana.Codecs.Pcm;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Containers.Wave;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana.Tests
{
    public class PlaybackTests
    {
        private static readonly MediaEngine engine = new MediaEngineBuilder()
            .AddContainer(new MpegPsReaderFactory())
            .AddVideoDecoder(new Mpeg1DecoderFactory())
            .AddAudioDecoder(new Mp2DecoderFactory())
            .AddContainer(new WaveReaderFactory())
            .AddAudioDecoder(new PcmDecoderFactory())
            .Build();

        [Fact]
        public async Task OneIndexFeedsBothClocksUntilTheLastFrameExpires()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            MediaBufferAllocator pool = new(long.MaxValue, MemoryPool<byte>.Shared);
            await using ContainerSession container = await engine.OpenContainerAsync(source, pool, new());
            source.Reads.Clear();
            await using PlaybackSession player = engine.OpenPlayback(container);
            Assert.Empty(source.Reads);
            Assert.True(player.CanSeek);
            Assert.NotNull(player.VideoStream);
            Assert.NotNull(player.AudioStream);
            Assert.NotNull(player.Origin);
            Assert.NotNull(player.Duration);
            await Assert.ThrowsAsync<ObjectDisposedException>(async () => await container.ReadPacketAsync());
            TimeSpan start = ToTime(player.Origin.Value);
            TimeSpan length = player.Duration.Value;
            TimeSpan previous = TimeSpan.MinValue;
            TimeSpan deadline = TimeSpan.Zero;
            int pictures = 0;
            int samples = 0;
            await player.AdvanceAsync(TimeSpan.Zero, Present);
            Assert.Equal(0, pictures + samples);
            for (int tick = 0; tick < 100; tick++)
            {
                TimeSpan next = TimeSpan.FromTicks(length.Ticks * (tick + 1) / 100);
                deadline = next;
                await player.AdvanceAsync(next - player.Position, Present);
                Assert.Equal(next, player.Position);
                Assert.Equal(tick == 99, player.HasEnded);
            }
            Assert.Equal(30, pictures);
            Assert.Equal(46 * 1152, samples);
            await player.AdvanceAsync(TimeSpan.FromSeconds(1), Unexpected);
            await player.DisposeAsync();
            Assert.Equal(0, pool.AllocatedBytes);
            Assert.False(source.IsDisposed);

            ValueTask Present(DecodedMediaFrame frame, CancellationToken token)
            {
                MediaTimestamp time = (frame.Video?.Timestamp ?? frame.Audio?.Timestamp)!.Value;
                TimeSpan position = ToTime(time) - start;
                Assert.True(position >= previous);
                Assert.True(position >= player.Position && position < deadline);
                previous = position;
                if (frame.Audio is AudioFrame audio)
                {
                    samples += audio.SamplesPerChannel;
                }
                else
                {
                    pictures++;
                }
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task LeadQueuesOnlyAudioAndMutedPlaybackKeepsVideoOnItsClock()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source,
                new() { AudioLead = TimeSpan.FromMilliseconds(60) });
            int index = player.AudioStream!.StreamIndex;
            int blocks = 0;
            int pictures = 0;
            await player.AdvanceAsync(TimeSpan.Zero, Present);
            Assert.Equal(3, blocks);
            Assert.Equal(0, pictures);
            await player.SelectAudioStreamAsync(null);
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(310), Present);
            Assert.Equal(3, blocks);
            Assert.Equal(8, pictures);
            await Assert.ThrowsAsync<ArgumentException>(async () => await player.SelectAudioStreamAsync(player.VideoStream!.StreamIndex));
            await player.SelectAudioStreamAsync(index);
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(10), Present);
            Assert.True(blocks > 3);
            Assert.Equal(8, pictures);

            ValueTask Present(DecodedMediaFrame frame, CancellationToken token)
            {
                if (frame.Kind == MediaKind.Audio)
                {
                    Assert.Equal(index, frame.StreamIndex);
                    if (blocks == 3)
                    {
                        TimeSpan offset = ToTime(frame.Audio!.Timestamp!.Value) - ToTime(player.Origin!.Value);
                        Assert.InRange(offset, TimeSpan.FromMilliseconds(310), TimeSpan.FromMilliseconds(310.025));
                    }
                    blocks++;
                }
                else
                {
                    pictures++;
                }
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task SeekAfterEofMatchesSequentialPictureAndExactPcmSuffix()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source);
            List<(TimeSpan Start, byte[] Hash)> reference = [];
            using MemoryStream sound = new();
            TimeSpan origin = ToTime(player.Origin!.Value);
            await player.AdvanceAsync(TimeSpan.FromSeconds(5), Capture);
            Assert.True(player.HasEnded);
            byte[] pcm = sound.ToArray();
            foreach (int ms in new[] { 653, 1081, 190, 462, 0 })
            {
                TimeSpan target = TimeSpan.FromMilliseconds(ms);
                if (ms == 0) { await player.RewindAsync(); }
                else { await player.SeekAsync(target); }
                Assert.False(player.HasEnded);
                int firstSample = (ms * 44100 + 999) / 1000;
                int count = pcm.Length / (46 * 1152);
                sound.SetLength(0);
                byte[]? first = null;
                await player.AdvanceAsync(TimeSpan.FromSeconds(5), (frame, _) =>
                {
                    if (frame.Audio is AudioFrame audio) { sound.Write(audio.GetPlane(0).Span); }
                    if (frame.Video is VideoFrame video) { first ??= SHA256.HashData(video.Data.Span); }
                    return ValueTask.CompletedTask;
                });
                Assert.Equal(pcm.AsSpan(firstSample * count), sound.ToArray().AsSpan());
                Assert.Equal(reference.LastOrDefault(item => item.Start <= target, reference[0]).Hash, first);
                Assert.True(player.HasEnded);
            }

            ValueTask Capture(DecodedMediaFrame frame, CancellationToken token)
            {
                if (frame.Audio is AudioFrame audio) { sound.Write(audio.GetPlane(0).Span); }
                if (frame.Video is VideoFrame video)
                {
                    reference.Add((ToTime(video.Timestamp!.Value) - origin, SHA256.HashData(video.Data.Span)));
                }
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task LoopCarriesElapsedTimeAcrossSeveralPassesWithoutDroppingTailPictures()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source, new() { EnableAudio = false, Loop = true });
            Assert.Null(player.AudioStream);
            TimeSpan length = player.Duration!.Value;
            List<byte[]> frames = [];
            await player.AdvanceAsync(length + length + TimeSpan.FromMilliseconds(1), (frame, _) =>
            {
                frames.Add(SHA256.HashData(frame.Video!.Data.Span));
                return ValueTask.CompletedTask;
            });
            Assert.False(player.HasEnded);
            Assert.Equal(2, player.LoopCount);
            Assert.Equal(TimeSpan.FromMilliseconds(1), player.Position);
            Assert.Equal(61, frames.Count);
            for (int i = 30; i < frames.Count; i++)
            {
                Assert.Equal(frames[i % 30], frames[i]);
            }
        }

        [Fact]
        public async Task FailureClosesPlaybackButRetainedFramesOutliveSession()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            MediaBufferAllocator allocator = new(long.MaxValue);
            await using ContainerSession container = await engine.OpenContainerAsync(source, allocator, new());
            await using PlaybackSession player = engine.OpenPlayback(container);
            AudioFrame? retained = null;
            await Assert.ThrowsAsync<IOException>(async () => await player.AdvanceAsync(TimeSpan.FromMilliseconds(20), async (frame, _) =>
            {
                await Assert.ThrowsAsync<InvalidOperationException>(async () => await player.RewindAsync());
                retained = frame.Audio!.Retain();
                throw new IOException();
            }));
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await player.AdvanceAsync(TimeSpan.Zero, Unexpected));
            await player.DisposeAsync();
            Assert.NotNull(retained);
            Assert.NotEmpty(retained.GetPlane(0).ToArray());
            retained.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task SharedReadBudgetSurvivesRewind()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source, inputOptions: new() { MaxFrameReads = 2 });
            await player.AdvanceAsync(TimeSpan.Zero, Unexpected);
            await player.RewindAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await player.AdvanceAsync(TimeSpan.Zero, Unexpected));
        }

        [Fact]
        public async Task SingleStreamCanBeSequentialAndFailedTransferKeepsTheContainer()
        {
            byte[] data = WaveTestInput.File(("fmt ", WaveTestInput.Format()), ("data", new byte[19200]));
            await using StreamByteSource source = new(new MemoryStream(data));
            await using ContainerSession input = await engine.OpenContainerAsync(source);
            Assert.Throws<NotSupportedException>(() => engine.OpenPlayback(input, new() { Loop = true }));
            await using PlaybackSession player = engine.OpenPlayback(input);
            Assert.False(player.CanSeek);
            await Assert.ThrowsAsync<NotSupportedException>(async () => await player.RewindAsync());
            int samples = 0;
            await player.AdvanceAsync(TimeSpan.FromSeconds(1), (frame, _) =>
            {
                samples += frame.Audio!.SamplesPerChannel;
                return ValueTask.CompletedTask;
            });
            Assert.Equal(4800, samples);
            Assert.Equal(TimeSpan.FromMilliseconds(100), player.Duration);
            Assert.True(player.HasEnded);
        }

        [Fact]
        public async Task SwitchingIndexedAacTracksPreservesAvcAndRestartsAtTheRequestedSample()
        {
            MediaEngine mp4 = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory())
                .AddVideoDecoder(new H264DecoderFactory()).AddAudioDecoder(new AacDecoderFactory()).Build();
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Metadata", "track-metadata.mp4");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using PlaybackSession player = await mp4.OpenPlaybackAsync(source);
            int second = player.Streams.Last(stream => stream.Kind == MediaKind.Audio).StreamIndex;
            Assert.NotEqual(second, player.AudioStream!.StreamIndex);
            TimeSpan position = TimeSpan.FromTicks(6530001);
            using MemoryStream pcm = new();
            List<MediaTimestamp> pictures = [];
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), Capture);
            Assert.True(player.HasEnded);
            Assert.Equal(8, pictures.Count);
            Assert.Equal(76800 * sizeof(float), pcm.Length);
            byte[] reference = pcm.ToArray();
            MediaTimestamp[] original = pictures.ToArray();
            await player.RewindAsync();
            pictures.Clear();
            await player.AdvanceAsync(position, Capture);
            await player.SelectAudioStreamAsync(second);
            Assert.Equal(second, player.AudioStream!.StreamIndex);
            pcm.SetLength(0);
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), Capture);
            Assert.Equal(original, pictures);
            int offset = (int)Math.Ceiling(position.TotalSeconds * 48000);
            Assert.Equal(reference.Length - offset * sizeof(float), pcm.Length);
            ReadOnlySpan<float> expected = MemoryMarshal.Cast<byte, float>(reference.AsSpan(offset * sizeof(float)));
            ReadOnlySpan<float> actual = MemoryMarshal.Cast<byte, float>(pcm.ToArray());
            double power = 0;
            double noise = 0;
            for (int i = 0; i < expected.Length; i++)
            {
                double difference = expected[i] - actual[i];
                power += expected[i] * expected[i];
                noise += difference * difference;
            }
            Assert.InRange(10 * Math.Log10(power / noise), 45, double.PositiveInfinity);
            await player.SeekAsync(position);
            pictures.Clear();
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(1), Capture);
            Assert.Equal(position, ToTime(Assert.Single(pictures)) - ToTime(player.Origin!.Value));

            ValueTask Capture(DecodedMediaFrame frame, CancellationToken token)
            {
                if (frame.Audio is AudioFrame audio)
                {
                    Assert.Equal(player.AudioStream!.StreamIndex, frame.StreamIndex);
                    pcm.Write(audio.GetPlane(0).Span);
                }
                if (frame.Video is VideoFrame video) { pictures.Add(video.Timestamp!.Value); }
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task SeekingToTheEndClearsQueuedFramesEvenWhenChangingTracks()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source);
            int audio = player.AudioStream!.StreamIndex;
            await player.AdvanceAsync(TimeSpan.Zero, Unexpected);
            TimeSpan end = player.Duration!.Value;
            await player.SeekAsync(end);
            await player.SelectAudioStreamAsync(null);
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(1), Unexpected);
            Assert.True(player.HasEnded);
            await player.SelectAudioStreamAsync(audio);
            Assert.Equal(end, player.Duration);
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(1), Unexpected);
            Assert.True(player.HasEnded);
            await player.RewindAsync();
            Assert.False(player.HasEnded);
        }

        [Fact]
        public async Task CancellationDisposesQueuedFramesAndHonorsTheSharedBudget()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source);
            using CancellationTokenSource stop = new();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await player.AdvanceAsync(
                TimeSpan.FromSeconds(1), async (_, token) =>
                {
                    Assert.Equal(stop.Token, token);
                    await stop.CancelAsync();
                }, stop.Token));
            await player.DisposeAsync();
            Assert.Equal(0, player.AllocatedBufferBytes);
            await Assert.ThrowsAsync<MediaMemoryLimitException>(async () =>
                await engine.OpenPlaybackAsync(source, inputOptions: new() { BufferBudgetBytes = 1 }));
            await using PlaybackSession limited = await engine.OpenPlaybackAsync(source, inputOptions: new() { MaxPacketReads = 1 });
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await limited.AdvanceAsync(TimeSpan.Zero, Unexpected));
        }

        [Fact]
        public async Task MatroskaCanChangeSampleRateAndRestartWithNoDeclaredPresentationRange()
        {
            MediaEngine matroska = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddVideoDecoder(new H264DecoderFactory()).AddAudioDecoder(new AacDecoderFactory()).Build();
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "movie-two-audio.mkv");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using PlaybackSession player = await matroska.OpenPlaybackAsync(source);
            int second = player.Streams.Last(stream => stream.Kind == MediaKind.Audio).StreamIndex;
            int pictures = 0;
            int samples = 0;
            int rate = 48000;
            Assert.Null(player.Duration);
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(500), Check);
            Assert.True(samples > 0);
            MediaTimestamp? origin = player.Origin;
            Assert.NotNull(origin);
            await player.SelectAudioStreamAsync(second);
            rate = 44100;
            samples = 0;
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), Check);
            Assert.True(samples > 0);
            Assert.Equal(30, pictures);
            Assert.Equal(origin, player.Origin);
            Assert.NotNull(player.Duration);
            Assert.True(player.HasEnded);
            pictures = 0;
            samples = 0;
            await player.RewindAsync();
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), Check);
            Assert.Equal(30, pictures);
            Assert.True(samples > 44100);

            ValueTask Check(DecodedMediaFrame frame, CancellationToken token)
            {
                if (frame.Audio is AudioFrame audio)
                {
                    Assert.Equal(rate, audio.Format.SampleRate);
                    Assert.Equal(player.AudioStream!.StreamIndex, frame.StreamIndex);
                    samples += audio.SamplesPerChannel;
                }
                else { pictures++; }
                return ValueTask.CompletedTask;
            }
        }

        private static ValueTask Unexpected(DecodedMediaFrame frame, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected frame.");

        private static TimeSpan ToTime(MediaTimestamp time) =>
            TimeSpan.FromTicks(time.Rescale(TimeBase.TimeSpanTicks, TimestampRounding.NearestEven).Value);

        private static async Task<TrackingRandomAccessSource> OpenSourceAsync() =>
            new(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg")), maxRead: 97);
    }
}
