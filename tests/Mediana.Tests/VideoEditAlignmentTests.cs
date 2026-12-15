// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;

namespace Mediana.Tests
{
    public class VideoEditAlignmentTests
    {
        private static readonly MediaEngine engine = new MediaEngineBuilder()
            .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
            .AddVideoDecoder(new H264DecoderFactory())
            .AddAudioDecoder(new AacDecoderFactory())
            .Build();
        private static readonly MediaOpenOptions aligned = new() { AlignVideoToFirstFrame = true };

        [Fact]
        public async Task VariableFrameRateEditMatchesTheMovieDemuxerAtEveryPicture()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "FrameRate", "frame-rate-edited.mp4");
            await using TrackingRandomAccessSource input = new(await File.ReadAllBytesAsync(path));
            await using VideoSession session = await engine.OpenVideoAsync(input, aligned);
            int[] ticks = [0, 3003, 6006, 9009, 12012, 15015, 19515, 24015, 28515, 33015, 37515,
                42015, 46515, 51015, 55515, 60015, 61815, 63615];
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (int tick in ticks)
            {
                using VideoFrame? frame = await session.ReadFrameAsync();
                Assert.NotNull(frame);
                Assert.Equal(new MediaTimestamp(tick, new(1, 90000)), frame.Timestamp);
                AppendFrame(hash, frame);
            }
            Assert.Null(await session.ReadFrameAsync());
            Assert.Equal("6e4715f7cb74bc929d3130730bfc2f93a3a619077aa8d0dd702f4410e6d4cbc8",
                Convert.ToHexStringLower(hash.GetHashAndReset()));
        }

        [Fact]
        public async Task ReorderedVideoSelectsByOriginalPtsAndKeepsTheSamePixelsThroughSeeks()
        {
            byte[] bytes = await EditedMovieAsync();
            await using TrackingRandomAccessSource input = new(bytes);
            await using VideoSession raw = await engine.OpenVideoAsync(input);
            List<string> hashes = [];
            while (await raw.ReadFrameAsync() is VideoFrame frame)
            {
                using (frame)
                {
                    Assert.Equal(Milliseconds(hashes.Count * 200 - 50), frame.Timestamp);
                    hashes.Add(Hash(frame));
                }
            }
            Assert.Equal(8, hashes.Count);
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using (ContainerSession container = await engine.OpenContainerAsync(input, allocator, aligned))
            await using (VideoSession session = engine.OpenVideo(container))
            {
                Assert.True(session.CanSeek);
                foreach (int index in new[] { 2, 0, 1, 2 })
                {
                    MediaTimestamp time = Milliseconds(index * 200);
                    await session.SeekAsync(time);
                    using VideoFrame? selected = await session.ReadFrameAtOrAfterAsync(time);
                    Assert.NotNull(selected);
                    Assert.Equal(time, selected.Timestamp);
                    Assert.Equal(hashes[index + 1], Hash(selected));
                }
                Assert.Null(await session.ReadFrameAsync());
                await session.SeekAsync(Milliseconds(750));
                Assert.Null(await session.ReadFrameAsync());
                await session.SeekAsync(Milliseconds(0));
                using VideoFrame? first = await session.ReadFrameAsync();
                Assert.NotNull(first);
                Assert.Equal(hashes[1], Hash(first));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task LeadingEmptyEditAndPartialFinalPictureKeepTheirExactDurations(bool wide)
        {
            byte[] bytes = Mp4EditTestData.Replace(await Mp4TestData.ReadAsync("avc-tail.mov"), wide,
                (37, -1, 65536), (470, 1792, 65536));
            await using TrackingRandomAccessSource input = new(bytes);
            await using VideoSession session = await engine.OpenVideoAsync(input, aligned);
            foreach (int index in new[] { 0, 1, 2 })
            {
                using VideoFrame? frame = await session.ReadFrameAsync();
                Assert.NotNull(frame);
                Assert.Equal(Milliseconds(37 + index * 200), frame.Timestamp);
                MediaDuration duration = frame.Duration!.Value;
                Assert.Equal(Milliseconds(index == 2 ? 70 : 200), new(duration.Value, duration.TimeBase));
            }
            Assert.Null(await session.ReadFrameAsync());
        }

        [Fact]
        public async Task VideoAlignmentDoesNotMoveAudioOrChangeItsSampleCount()
        {
            byte[] bytes = await EditedMovieAsync();
            await using TrackingRandomAccessSource input = new(bytes);
            List<MediaTimestamp> pictures = [];
            using MemoryStream audio = new();
            await using (PlaybackSession original = await engine.OpenPlaybackAsync(input))
            {
                await original.AdvanceAsync(TimeSpan.FromSeconds(2), Collect);
                Assert.Equal([Milliseconds(0), Milliseconds(150), Milliseconds(350), Milliseconds(550)], pictures);
            }
            byte[] reference = audio.ToArray();
            Assert.Equal(76800 * sizeof(float), reference.Length);
            audio.SetLength(0);
            pictures.Clear();
            await using PlaybackSession player = await engine.OpenPlaybackAsync(input, inputOptions: aligned);
            await player.AdvanceAsync(TimeSpan.FromSeconds(2), Collect);
            Assert.True(player.HasEnded);
            Assert.Equal([Milliseconds(0), Milliseconds(200), Milliseconds(400)], pictures);
            Assert.Equal(reference, audio.ToArray());
            pictures.Clear();
            await player.SeekAsync(TimeSpan.FromMilliseconds(225));
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(200), (frame, _) =>
            {
                if (frame.Video is VideoFrame video)
                {
                    pictures.Add(video.Timestamp!.Value);
                }
                return ValueTask.CompletedTask;
            });
            Assert.Equal([Milliseconds(225), Milliseconds(400)], pictures);

            ValueTask Collect(DecodedMediaFrame frame, CancellationToken token)
            {
                if (frame.Video is VideoFrame video)
                {
                    pictures.Add(video.Timestamp!.Value);
                }
                if (frame.Audio is AudioFrame pcm)
                {
                    Assert.Equal(new MediaTimestamp(audio.Length / sizeof(float), new(1, 48000)), pcm.Timestamp);
                    audio.Write(pcm.GetPlane(0).Span);
                }
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task EmptyEditConsumesNoVideoPacketsAndMissingEditRetainsEveryFrame()
        {
            byte[] original = await Mp4TestData.ReadAsync("avc-tail.mov");
            await using TrackingRandomAccessSource empty = new(Mp4EditTestData.Replace((byte[])original.Clone(), false, (0, 7, 65536)));
            await using VideoSession selection = await engine.OpenVideoAsync(empty, aligned);
            empty.Reads.Clear();
            Assert.Null(await selection.ReadFrameAsync());
            Assert.Empty(empty.Reads);
            await using TrackingRandomAccessSource unedited = new(Mp4EditTestData.Replace(original, false));
            await using VideoSession complete = await engine.OpenVideoAsync(unedited, aligned);
            for (int i = 0; i < 6; i++)
            {
                using VideoFrame? frame = await complete.ReadFrameAsync();
                Assert.NotNull(frame);
                Assert.Equal(Milliseconds(i * 200), frame.Timestamp);
            }
            Assert.Null(await complete.ReadFrameAsync());
        }

        [Fact]
        public async Task FirstSeekToALaterGopSkipsTheOpeningPicturesAndKeepsTheExactEditShift()
        {
            byte[] bytes = await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4");
            Mp4TestData.SetUInt32(bytes, "elst", 8, 11500);
            Mp4TestData.SetUInt32(bytes, "elst", 12, 4096 + 512);
            await using TrackingRandomAccessSource input = new(bytes);
            MediaTimestamp target = Milliseconds(7800);
            string expected;
            long offset;
            await using (Mp4Reader index = await Mp4Reader.OpenAsync(input, new MediaBufferAllocator(1024 * 1024)))
            {
                offset = index.GetSampleInfo(0, 40).Offset;
            }
            await using (VideoSession sequential = await engine.OpenVideoAsync(input, aligned))
            {
                using VideoFrame? frame = await sequential.ReadFrameAtOrAfterAsync(target);
                Assert.NotNull(frame);
                Assert.Equal(target, frame.Timestamp);
                expected = Hash(frame);
            }
            MediaOpenOptions options = aligned with { MaxPacketReads = 1, MaxFrameReads = 1 };
            await using VideoSession session = await engine.OpenVideoAsync(input, options);
            input.Reads.Clear();
            await session.SeekAsync(target);
            using VideoFrame? selected = await session.ReadFrameAtOrAfterAsync(target);
            Assert.NotNull(selected);
            Assert.Equal(target, selected.Timestamp);
            Assert.Equal(expected, Hash(selected));
            Assert.Equal(offset, Assert.Single(input.Reads).Offset);
        }

        [Fact]
        public async Task TargetedReadsCanOmitNonReferencePrerollButPlainReadsKeepIt()
        {
            byte[] bytes = await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4");
            Mp4TestData.SetUInt32(bytes, "elst", 12, 4096 + 512);
            await using TrackingRandomAccessSource input = new(bytes);
            MediaTimestamp target = Milliseconds(1600);
            await using VideoSession plain = await engine.OpenVideoAsync(input, aligned);
            await plain.SeekAsync(target);
            List<string> pictures = [];
            for (int index = 0; index < 9; index++)
            {
                using VideoFrame? frame = await plain.ReadFrameAsync();
                Assert.NotNull(frame);
                Assert.Equal(Milliseconds(index * 200), frame.Timestamp);
                pictures.Add(Hash(frame));
            }

            await using VideoSession selection = await engine.OpenVideoAsync(input, aligned with { MaxFrameReads = 7 });
            await selection.SeekAsync(target);
            using VideoFrame? selected = await selection.ReadFrameAtOrAfterAsync(target);
            Assert.NotNull(selected);
            Assert.Equal(target, selected.Timestamp);
            Assert.Equal(pictures[^1], Hash(selected));
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await selection.ReadFrameAsync());

            await using PlaybackSession player = await engine.OpenPlaybackAsync(input, new() { EnableAudio = false }, aligned);
            await player.SeekAsync(TimeSpan.FromMilliseconds(1500));
            List<string> presented = [];
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(100), (frame, _) =>
            {
                VideoFrame picture = Assert.IsType<VideoFrame>(frame.Video);
                Assert.Equal(Milliseconds(1500), picture.Timestamp);
                MediaDuration duration = picture.Duration!.Value;
                Assert.Equal(Milliseconds(100), new(duration.Value, duration.TimeBase));
                presented.Add(Hash(picture));
                return ValueTask.CompletedTask;
            });
            Assert.Equal(pictures[7], Assert.Single(presented));
        }

        [Fact]
        public async Task FragmentIndexPreservesWhetherParameterSetsCanChangeInBand()
        {
            byte[] bytes = await Mp4TestData.ReadAsync("fragment-signed.mp4");
            int entry = Mp4TestData.PayloadOffset(bytes, "stsd") + 12;
            Assert.True(bytes.AsSpan(entry, 4).SequenceEqual("avc1"u8));
            MediaTimestamp target = Milliseconds(250);
            await using TrackingRandomAccessSource source = new(bytes);
            await using VideoSession fixedParameters = await engine.OpenVideoAsync(source, aligned);
            Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian("avc1"u8), fixedParameters.Stream.CodecFourCc);
            source.Reads.Clear();
            await fixedParameters.SeekAsync(target);
            Assert.Single(source.Reads);
            using VideoFrame? expected = await fixedParameters.ReadFrameAtOrAfterAsync(target);
            Assert.NotNull(expected);

            byte[] inBand = (byte[])bytes.Clone();
            "avc3"u8.CopyTo(inBand.AsSpan(entry));
            await using TrackingRandomAccessSource alternate = new(inBand);
            await using VideoSession changing = await engine.OpenVideoAsync(alternate, aligned);
            Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian("avc3"u8), changing.Stream.CodecFourCc);
            alternate.Reads.Clear();
            await changing.SeekAsync(target);
            Assert.True(alternate.Reads.Count > 1);
            using VideoFrame? actual = await changing.ReadFrameAtOrAfterAsync(target);
            Assert.NotNull(actual);
            Assert.Equal(expected.Timestamp, actual.Timestamp);
            Assert.Equal(Hash(expected), Hash(actual));
        }

        [Fact]
        public async Task EditBetweenComplementaryFieldsAlignsToTheNextCompleteFrame()
        {
            byte[] bytes = await Mp4TestData.ReadAsync("avc-paff-b-cabac.mp4");
            Mp4TestData.SetUInt32(bytes, "elst", 12, 1024 + 256);
            await using TrackingRandomAccessSource input = new(bytes);
            MediaTimestamp target = new(1, new(1, 12));
            await using VideoSession sequential = await engine.OpenVideoAsync(input, aligned);
            using VideoFrame? expected = await sequential.ReadFrameAtOrAfterAsync(target);
            Assert.NotNull(expected);
            Assert.Equal(target, expected.Timestamp);
            await using VideoSession sought = await engine.OpenVideoAsync(input, aligned);
            await sought.SeekAsync(target);
            using VideoFrame? frame = await sought.ReadFrameAtOrAfterAsync(target);
            Assert.NotNull(frame);
            Assert.Equal(expected.Timestamp, frame.Timestamp);
            Assert.Equal(Hash(expected), Hash(frame));
        }

        [Fact]
        public async Task LongLeadingCutStartsAtAnIndexedRestartAndChargesPrerollToTheReadBudget()
        {
            byte[] bytes = await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4");
            Mp4TestData.SetUInt32(bytes, "elst", 8, 2000);
            Mp4TestData.SetUInt32(bytes, "elst", 12, 4096 + 8 * 10240 + 512);
            await using TrackingRandomAccessSource input = new(bytes);
            await using VideoSession session = await engine.OpenVideoAsync(input, aligned with { MaxPacketReads = 16 });
            using VideoFrame? frame = await session.ReadFrameAsync();
            Assert.NotNull(frame);
            Assert.Equal(Milliseconds(0), frame.Timestamp);
            await using VideoSession limited = await engine.OpenVideoAsync(input, aligned with { MaxFrameReads = 1 });
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await limited.ReadFrameAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await limited.ReadFrameAsync());
        }

        [Fact]
        public async Task OpeningAndSeekingPastTheEditReadNoPayloadAndCancelledPrerollReleasesTheBudget()
        {
            await using TrackingRandomAccessSource input = new(await EditedMovieAsync());
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using (ContainerSession container = await engine.OpenContainerAsync(input, allocator, aligned))
            {
                input.Reads.Clear();
                await using VideoSession session = engine.OpenVideo(container);
                await session.SeekAsync(Milliseconds(750));
                Assert.Null(await session.ReadFrameAsync());
                Assert.Empty(input.Reads);
                using CancellationTokenSource cancellation = new();
                input.AfterRead = cancellation.Cancel;
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                    await session.SeekAsync(Milliseconds(200), cancellation.Token));
                await Assert.ThrowsAsync<InvalidOperationException>(async () => await session.ReadFrameAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(input.IsDisposed);
        }

        [Fact]
        public async Task AlignmentDoesNotExposeAFrameFromBeyondAShortEdit()
        {
            byte[] bytes = await EditedMovieAsync();
            Mp4TestData.SetUInt32(bytes, "elst", 8, 100);
            await using TrackingRandomAccessSource input = new(bytes);
            await using VideoSession session = await engine.OpenVideoAsync(input, aligned);
            input.Reads.Clear();
            await session.SeekAsync(Milliseconds(50));
            Assert.Null(await session.ReadFrameAsync());
            Assert.Empty(input.Reads);
            await session.SeekAsync(Milliseconds(0));
            Assert.Null(await session.ReadFrameAsync());
        }

        [Theory]
        [InlineData(31, PlaybackFrameSelection.AtOrAfter, 3003)]
        [InlineData(170, PlaybackFrameSelection.AtOrAfter, 19515)]
        [InlineData(180, PlaybackFrameSelection.AtOrAfter, 19515)]
        [InlineData(650, PlaybackFrameSelection.AtOrAfter, 60015)]
        [InlineData(30, PlaybackFrameSelection.PreviousRandomAccess, 0)]
        public async Task ClockedFrameSeekSelectsVisiblePictureOnAnEditedVariableFrameRateTrack(
            int milliseconds, PlaybackFrameSelection selection, int expectedTick)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "FrameRate", "frame-rate-edited.mp4");
            await using TrackingRandomAccessSource source = new(await File.ReadAllBytesAsync(path));
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source,
                new() { EnableAudio = false }, aligned);
            MediaTimestamp expected = new(expectedTick, new(1, 90000));
            using VideoFrame? picture = await player.SeekFrameAsync(TimeSpan.FromMilliseconds(milliseconds), selection);
            Assert.NotNull(picture);
            Assert.Equal(expected, picture.Timestamp);
            using VideoFrame? repeated = await player.SeekFrameAsync(player.Position, selection);
            Assert.NotNull(repeated);
            Assert.Equal(expected, repeated.Timestamp);
            await using VideoSession reference = await engine.OpenVideoAsync(source, aligned);
            using VideoFrame? sequential = await reference.ReadFrameAtOrAfterAsync(expected);
            Assert.NotNull(sequential);
            Assert.Equal(Hash(sequential), Hash(picture));
        }

        private static async Task<byte[]> EditedMovieAsync()
        {
            byte[] bytes = await Mp4TestData.ReadAsync();
            Mp4TestData.SetUInt32(bytes, "elst", 8, 750);
            Mp4TestData.SetUInt32(bytes, "elst", 12, 4096 + 512);
            return bytes;
        }

        private static MediaTimestamp Milliseconds(int value) => new(value, new(1, 1000));

        private static string Hash(VideoFrame frame)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            AppendFrame(hash, frame);
            return Convert.ToHexString(hash.GetHashAndReset());
        }

        private static void AppendFrame(IncrementalHash hash, VideoFrame frame)
        {
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    hash.AppendData(frame.GetRow(plane, row));
                }
            }
        }
    }
}
