// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Codecs.Mp2;
using Mediana.Codecs.Mpeg2;
using Mediana.Containers.MpegTs;
using Mediana.Core.Audio;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;

namespace Mediana.Tests
{
    public class PlaybackFrameTests
    {
        private static readonly MediaEngine engine = new MediaEngineBuilder()
            .AddContainer(new MpegPsReaderFactory())
            .AddVideoDecoder(new Mpeg1DecoderFactory())
            .AddAudioDecoder(new Mp2DecoderFactory())
            .Build();

        [Theory]
        [InlineData(PlaybackFrameSelection.AtOrAfter, 653, 17)]
        [InlineData(PlaybackFrameSelection.AtOrAfter, 420, 11)]
        [InlineData(PlaybackFrameSelection.AtOrAfter, 0, 0)]
        [InlineData(PlaybackFrameSelection.PreviousRandomAccess, 653, 12)]
        [InlineData(PlaybackFrameSelection.PreviousRandomAccess, 420, 0)]
        [InlineData(PlaybackFrameSelection.PreviousRandomAccess, 1081, 24)]
        public async Task FrameSeekReturnsTheOriginalPictureThenResumesWithSynchronizedPcm(
            PlaybackFrameSelection selection, int milliseconds, int picture)
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source);
            List<(MediaTimestamp Start, string Hash)> frames = [];
            using MemoryStream pcm = new();
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), Capture);
            Assert.Equal(30, frames.Count);
            Assert.True(player.HasEnded);
            byte[] reference = pcm.ToArray();
            (MediaTimestamp start, string hash) = frames[picture];
            string[] suffix = frames.Skip(picture + 1).Select(item => item.Hash).ToArray();
            frames.Clear();
            pcm.SetLength(0);

            using VideoFrame? selected = await player.SeekFrameAsync(TimeSpan.FromMilliseconds(milliseconds), selection);
            Assert.NotNull(selected);
            Assert.Equal(start, selected.Timestamp);
            MediaTimestamp origin = player.Origin!.Value;
            Assert.Equal(ToTime(start) - ToTime(origin), player.Position);
            Assert.False(player.HasEnded);
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), Capture);
            Assert.True(player.HasEnded);
            Assert.Equal(suffix, frames.Select(item => item.Hash));
            MediaDuration offset = new MediaTimeRange(origin, start).Duration;
            int first = checked((int)new MediaTimestamp(offset.Value, offset.TimeBase)
                .Rescale(new(1, 44100), TimestampRounding.Ceiling).Value);
            int stride = reference.Length / (46 * 1152);
            Assert.Equal(reference.AsSpan(first * stride), pcm.ToArray().AsSpan());
            await player.DisposeAsync();
            Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(selected.Data.Span)));
            selected.Dispose();
            Assert.Equal(0, player.AllocatedBufferBytes);

            ValueTask Capture(DecodedMediaFrame frame, CancellationToken token)
            {
                if (frame.Audio is AudioFrame audio)
                {
                    pcm.Write(audio.GetPlane(0).Span);
                }
                if (frame.Video is VideoFrame video)
                {
                    frames.Add((video.Timestamp!.Value, Convert.ToHexString(SHA256.HashData(video.Data.Span))));
                }
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task RepeatedFrameSeeksUseTheSameIndexAndLeaveTheTailPlayable()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source, new() { EnableAudio = false });
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
                await player.SeekFrameAsync(TimeSpan.Zero, (PlaybackFrameSelection)100));
            source.Reads.Clear();
            foreach (int ms in new[] { 960, 480, 480, 0, 960 })
            {
                TimeSpan target = TimeSpan.FromMilliseconds(ms);
                using VideoFrame? selected = await player.SeekFrameAsync(target, PlaybackFrameSelection.PreviousRandomAccess);
                Assert.NotNull(selected);
                Assert.Equal(target, player.Position);
                Assert.True(source.Reads.Sum(item => item.Length) < source.Length / 2);
                source.Reads.Clear();
            }
            Assert.Null(await player.SeekFrameAsync(TimeSpan.FromMilliseconds(1180)));
            Assert.Equal(TimeSpan.FromMilliseconds(1180), player.Position);
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(20), Unexpected);
            Assert.True(player.HasEnded);
            Assert.Null(await player.SeekFrameAsync(player.Duration!.Value));
            Assert.True(player.HasEnded);
            using VideoFrame? first = await player.SeekFrameAsync(TimeSpan.Zero);
            Assert.NotNull(first);
            Assert.False(player.HasEnded);
        }

        [Fact]
        public async Task AudioOnlySelectionAndInvalidPositionsLeaveSessionUsable()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source, new() { EnableVideo = false });
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await player.SeekFrameAsync(TimeSpan.Zero));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await player.SeekFrameAsync(TimeSpan.FromTicks(-1)));
            await player.AdvanceAsync(TimeSpan.Zero, Unexpected);
            await player.SeekAsync(TimeSpan.FromMilliseconds(111));
        }

        [Fact]
        public async Task CancelledSeekAndExhaustedReadBudgetsReleaseAllFrameLeases()
        {
            await using TrackingRandomAccessSource source = await OpenSourceAsync();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source);
            using CancellationTokenSource stop = new();
            source.AfterRead = stop.Cancel;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await player.SeekFrameAsync(TimeSpan.FromMilliseconds(365), cancellationToken: stop.Token));
            source.AfterRead = null;
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await player.RewindAsync());
            await player.DisposeAsync();
            Assert.Equal(0, player.AllocatedBufferBytes);

            await using PlaybackSession limited = await engine.OpenPlaybackAsync(source,
                new() { EnableAudio = false }, new() { MaxFrameReads = 1 });
            using (VideoFrame? first = await limited.SeekFrameAsync(TimeSpan.Zero))
            {
                Assert.NotNull(first);
            }
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await limited.SeekFrameAsync(TimeSpan.Zero));
            await limited.DisposeAsync();
            Assert.Equal(0, limited.AllocatedBufferBytes);
        }

        private static ValueTask Unexpected(DecodedMediaFrame frame, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected frame.");

        private static TimeSpan ToTime(MediaTimestamp time) =>
            TimeSpan.FromTicks(time.Rescale(TimeBase.TimeSpanTicks, TimestampRounding.NearestEven).Value);

        private static async Task<TrackingRandomAccessSource> OpenSourceAsync() =>
            new(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg")), maxRead: 97);
    }
}
