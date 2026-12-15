// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Mp2;
using Mediana.Codecs.Mpeg2;
using Mediana.Codecs.Vp8;
using Mediana.Containers.Matroska;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;

namespace Mediana.Tests
{
    public class PlaybackVideoSelectionTests
    {
        private static readonly MediaEngine engine = new MediaEngineBuilder()
            .AddContainer(new MatroskaReaderFactory()).AddVideoDecoder(new Vp8DecoderFactory())
            .AddContainer(new MpegPsReaderFactory()).AddVideoDecoder(new Mpeg1DecoderFactory())
            .AddAudioDecoder(new Mp2DecoderFactory()).Build();

        [Fact]
        public async Task TurningVideoOffAndOnPreservesBufferedAudioAndTheOriginalClock()
        {
            await using TrackingRandomAccessSource source = new(await File.ReadAllBytesAsync(
                Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg")));
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source,
                new() { AudioLead = TimeSpan.FromMilliseconds(75) });
            MediaTimestamp? origin = player.Origin;
            int video = player.VideoStream!.StreamIndex;
            using MemoryStream pcm = new();
            List<MediaTimestamp> pictures = [];
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), Capture);
            byte[] original = pcm.ToArray();
            await player.RewindAsync();
            pcm.SetLength(0);
            pictures.Clear();
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(105), Capture);
            await player.SelectVideoStreamAsync(null);
            Assert.Null(player.VideoStream);
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await player.SelectAudioStreamAsync(null));
            int shown = pictures.Count;
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(502), Capture);
            Assert.Equal(shown, pictures.Count);
            await Assert.ThrowsAsync<ArgumentException>(async () => await player.SelectVideoStreamAsync(player.AudioStream!.StreamIndex));
            await player.SelectVideoStreamAsync(video);
            Assert.Equal(origin, player.Origin);
            Assert.Equal(TimeSpan.FromMilliseconds(607), player.Position);
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), Capture);
            Assert.Equal(original, pcm.ToArray());
            MediaDuration elapsed = new MediaTimeRange(origin!.Value, pictures[shown]).Duration;
            Assert.Equal(new MediaTimestamp(607, new(1, 1000)), new MediaTimestamp(elapsed.Value, elapsed.TimeBase));
            Assert.True(player.HasEnded);

            ValueTask Capture(DecodedMediaFrame frame, CancellationToken token)
            {
                if (frame.Video is VideoFrame picture)
                {
                    pictures.Add(picture.Timestamp!.Value);
                }
                else
                {
                    pcm.Write(frame.Audio!.GetPlane(0).Span);
                }
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task RestartingAnotherCameraUsesItsFormatAndFailedSwitchLeavesTheFirstPictureReady()
        {
            byte[] first = await KeyFrameAsync("altref.webm");
            byte[] second = await KeyFrameAsync("motion.webm");
            byte[] tracks = Field(0x1654AE6B, [.. MatroskaVideoTestData.Track(1, "V_VP8", 40_000_000),
                .. MatroskaVideoTestData.Track(2, "V_VP8", 40_000_000, 64, 48)]);
            byte[] cluster = Cluster(Unsigned(0xE7, 0), Block(track: 1, payload: first), Block(track: 2, payload: second),
                Block(track: 1, timestamp: 40, payload: first), Block(track: 2, timestamp: 40, payload: second));
            await using TrackingRandomAccessSource source = new(MatroskaReaderTestData.Document(
                Field(0x1549A966, InfoFields), tracks, cluster));
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source);
            await player.AdvanceAsync(TimeSpan.Zero, Unexpected);
            long pending = player.AllocatedBufferBytes;
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await player.SelectVideoStreamAsync(null));
            using CancellationTokenSource stop = new();
            source.AfterRead = stop.Cancel;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await player.SelectVideoStreamAsync(1, stop.Token));
            source.AfterRead = null;
            Assert.Equal(0, player.VideoStream!.StreamIndex);
            Assert.Equal(pending, player.AllocatedBufferBytes);
            List<(int Stream, int Width, MediaTimestamp Time)> seen = [];
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(15), Capture);
            await player.SelectVideoStreamAsync(1);
            source.Reads.Clear();
            await player.SelectVideoStreamAsync(1);
            Assert.Empty(source.Reads);
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(65), Capture);
            Assert.Equal([(0, 128, new MediaTimestamp(0, new(1, 1000))), (1, 64, new(15, new(1, 1000))),
                (1, 64, new(40, new(1, 1000)))], seen);
            await player.DisposeAsync();
            Assert.Equal(0, player.AllocatedBufferBytes);

            ValueTask Capture(DecodedMediaFrame frame, CancellationToken token)
            {
                seen.Add((frame.StreamIndex, frame.Video!.Format.Width, frame.Video.Timestamp!.Value));
                return ValueTask.CompletedTask;
            }
        }

        [Theory]
        [InlineData(33_333_333, 333_333)]
        [InlineData(33_333_350, 333_334)]
        [InlineData(33_333_450, 333_334)]
        public async Task RoundedPlaybackPositionsPreserveSubTickRestartBoundaries(ulong period, long projectedTicks)
        {
            byte[] key = await KeyFrameAsync("altref.webm");
            byte[] data = MatroskaVideoTestData.Document("V_VP8", period, Block(payload: key),
                Block(timestamp: 33, payload: key), Block(timestamp: 67, payload: key));
            await using TrackingRandomAccessSource source = new(data);
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source);
            using VideoFrame? second = await player.SeekFrameAsync(TimeSpan.FromMilliseconds(40),
                PlaybackFrameSelection.PreviousRandomAccess);
            Assert.NotNull(second);
            Assert.Equal(new MediaTimestamp((long)period, new(1, 1_000_000_000)), second.Timestamp);
            Assert.Equal(TimeSpan.FromTicks(projectedTicks), player.Position);
            foreach (PlaybackFrameSelection selection in new[] { PlaybackFrameSelection.AtOrAfter, PlaybackFrameSelection.PreviousRandomAccess })
            {
                using VideoFrame? same = await player.SeekFrameAsync(TimeSpan.FromTicks(projectedTicks), selection);
                Assert.NotNull(same);
                Assert.Equal(second.Timestamp, same.Timestamp);
            }
            using VideoFrame? previous = await player.SeekFrameAsync(TimeSpan.FromTicks(projectedTicks - 1),
                PlaybackFrameSelection.PreviousRandomAccess);
            Assert.NotNull(previous);
            Assert.Equal(player.Origin, previous.Timestamp);
            using VideoFrame? next = await player.SeekFrameAsync(TimeSpan.FromTicks(projectedTicks + 1));
            Assert.NotNull(next);
            Assert.Equal(new MediaTimestamp(2 * (long)period, new(1, 1_000_000_000)), next.Timestamp);
        }

        private static ValueTask Unexpected(DecodedMediaFrame frame, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected frame.");

        private static async Task<byte[]> KeyFrameAsync(string file)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Vp8", file);
            await using TrackingRandomAccessSource source = new(await File.ReadAllBytesAsync(path));
            await using ContainerSession container = await engine.OpenContainerAsync(source);
            using MediaPacket packet = await container.ReadPacketAtAsync(0, 0);
            return packet.Data.ToArray();
        }
    }
}
