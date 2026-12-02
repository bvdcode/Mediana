// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Processing;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class IndexedAvcHlsTranscodeTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task BidirectionalGroupsReproduceSegmentsWithUnchangedPresentationTimes(bool temporal)
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("hls-on-demand.mp4"));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie });
            H264EncoderOptions encoder = Encoder() with
            {
                TemporalQuantization = temporal,
                BidirectionalPrediction = new() { MaximumFrameDuration = new(1, new(1, 5)) }
            };
            await using AvcHlsTranscodeSession session = AvcHlsTranscodeSession.Create(reader, 0, new H264DecoderFactory(),
                Format(), new MediaDuration(6, new(1, 1)), allocator, encoder);
            long retained = allocator.AllocatedBytes;
            using MemoryStream initialization = new();
            await session.WriteInitializationAsync(initialization);
            int groupFrameCapacity = temporal ? 24 : 6;
            AvcHlsSegmentOptions options = new() { ParallelVideoGroupLimit = 3, ParallelVideoFrameCapacity = groupFrameCapacity };
            byte[]? repeated = null;
            foreach (int index in new[] { 1, 0, 1 })
            {
                using MemoryStream serial = new();
                await session.WriteSegmentAsync(index, serial, false, CancellationToken.None);
                using MemoryStream indexed = new();
                await session.WriteSegmentAsync(index, indexed, options, CancellationToken.None);
                Assert.Equal(serial.ToArray(), indexed.ToArray());
                if (index == 1)
                {
                    if (repeated is not null)
                    {
                        Assert.Equal(repeated, indexed.ToArray());
                    }
                    repeated = indexed.ToArray();
                }
                long clock = session.Stream.TimeBase.Denominator;
                ReadOnlyMemory<byte> track = Mp4TestBoxes.Get(indexed.ToArray(), "moof", "traf", "tfdt");
                Assert.Equal((ulong)(index * 6 * clock), Mp4TestBoxes.UInt64(track, 4));
                await using TrackingRandomAccessSource output = new([.. initialization.ToArray(), .. indexed.ToArray()]);
                await using (Mp4Reader decoded = await Mp4Reader.OpenAsync(output, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                {
                    MediaTimeRange presentation = decoded.GetPresentationRange(0)!.Value;
                    Assert.Equal(session.Windows[0].Start, presentation.Start);
                    Assert.Equal(session.Windows[^1].End, presentation.End);
                    Mp4SampleInfo opening = decoded.GetSampleInfo(0, 0);
                    Assert.Equal(session.Windows[index].Start, opening.PresentationTime);
                    Assert.True(opening.PresentationTime.CompareTo(opening.DecodeTime) > 0);
                }
                Assert.Equal(retained, allocator.AllocatedBytes);
            }
        }

        [Theory]
        [InlineData(2, false, 2)]
        [InlineData(3, true, 2)]
        [InlineData(3, true, 4)]
        public async Task AlignedGroupsReadEachAccessUnitOnceAndMatchOrderedEncoding(int parallelGroups, bool scale, int cadenceSeconds)
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("hls-on-demand.mp4"));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie });
            await using AvcHlsTranscodeSession session = Create(reader, allocator, scale, cadenceSeconds);
            long retained = allocator.AllocatedBytes;
            int encodedGroups = (6 + cadenceSeconds - 1) / cadenceSeconds;
            int groups = Math.Min(encodedGroups, Math.Min(parallelGroups, Environment.ProcessorCount + 1));
            AvcHlsSegmentOptions options = new() { ParallelVideoGroupLimit = parallelGroups };
            foreach (int segment in new[] { 1, 0, 1 })
            {
                using MemoryStream expected = new();
                await session.WriteSegmentAsync(segment, expected, false, CancellationToken.None);
                source.Reads.Clear();
                using MemoryStream actual = new();
                await session.WriteSegmentAsync(segment, actual, options, CancellationToken.None);

                int first = segment * 30;
                int packets = segment == 0 ? 31 : 30;
                long[] expectedOpeners = Enumerable.Range(0, groups)
                    .Select(group => reader.GetSampleInfo(0, first + group * encodedGroups / groups * cadenceSeconds * 5).Offset).ToArray();
                long[] expectedOffsets = Enumerable.Range(first, packets).Select(index => reader.GetSampleInfo(0, index).Offset).Order().ToArray();
                Assert.Equal(expectedOpeners, source.Reads.Take(groups).Select(read => read.Offset));
                Assert.Equal(expectedOffsets, source.Reads.Select(read => read.Offset).Order());
                Assert.Equal(expected.ToArray(), actual.ToArray());
                Assert.Equal(retained, allocator.AllocatedBytes);
            }
        }

        [Fact]
        public async Task FrameAlignedWindowsBetweenSourceKeyframesUseTheContinuousDecodePath()
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("hls-on-demand.mp4"));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie });
            MediaDuration oneSecond = new(1, new(1, 1));
            HlsVideoWindow[] windows = [new(0, new MediaTimestamp(1, new(1, 1)), oneSecond)];
            await using AvcHlsTranscodeSession session = AvcHlsTranscodeSession.Create(reader, 0, new H264DecoderFactory(),
                Format(), windows, allocator, Encoder(), new() { MaximumWidth = 32 });
            using MemoryStream expected = new();
            using MemoryStream actual = new();
            source.Reads.Clear();
            await session.WriteSegmentAsync(0, expected, false, CancellationToken.None);
            (long Offset, int Length)[] reads = source.Reads.ToArray();
            source.Reads.Clear();
            await session.WriteSegmentAsync(0, actual, new AvcHlsSegmentOptions { ParallelVideoGroupLimit = 3 }, CancellationToken.None);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            Assert.Equal(reads, source.Reads);
        }

        [Fact]
        public async Task SharedLimitsAndCancellationReleaseAllWorkersAndPermitRetry()
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("hls-on-demand.mp4"));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie });
            await using AvcHlsTranscodeSession session = Create(reader, allocator, scale: true);
            long retained = allocator.AllocatedBytes;
            AvcHlsSegmentOptions options = new() { ParallelVideoGroupLimit = 3 };

            using MemoryStream output = new();
            await Assert.ThrowsAsync<MediaMemoryLimitException>(() => session.WriteSegmentAsync(0, output,
                options with { Input = new() { BufferBudgetBytes = 1 } }, CancellationToken.None).AsTask());
            foreach (MediaOpenOptions limit in new MediaOpenOptions[] { new() { MaxPacketReads = 16 }, new() { MaxFrameReads = 16 } })
            {
                InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    session.WriteSegmentAsync(0, output, options with { Input = limit }, CancellationToken.None).AsTask());
                Assert.Contains("operation limit of 16", error.Message);
                Assert.Equal(retained, allocator.AllocatedBytes);
            }

            using CancellationTokenSource cancellation = new();
            int remaining = 15;
            source.AfterRead = () =>
            {
                if (--remaining == 0)
                {
                    cancellation.Cancel();
                }
            };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                session.WriteSegmentAsync(0, output, options, cancellation.Token).AsTask());
            source.AfterRead = null;
            Assert.Equal(0, output.Length);
            Assert.Equal(retained, allocator.AllocatedBytes);

            using MemoryStream expected = new();
            await session.WriteSegmentAsync(0, expected, false, CancellationToken.None);
            await session.WriteSegmentAsync(0, output, options, CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray());
            Assert.Equal(retained, allocator.AllocatedBytes);
        }

        private static AvcHlsTranscodeSession Create(Mp4Reader reader, MediaBufferAllocator allocator, bool scale, int cadenceSeconds = 2)
        {
            VideoPreparationOptions? preparation = scale ? new() { MaximumWidth = 32 } : null;
            return AvcHlsTranscodeSession.Create(reader, 0, new H264DecoderFactory(), Format(),
                new MediaDuration(6, new(1, 1)), allocator,
                Encoder() with { KeyFrameInterval = TimeSpan.FromSeconds(cadenceSeconds) }, preparation);
        }

        private static H264EncoderOptions Encoder() => new() { EntropyCoding = H264EntropyCoding.Cabac, Deblocking = new() };

        private static VideoFormat Format() => new(64, 48, VideoPixelFormat.Yuv420P8,
            new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709, ColorRange.Limited, ChromaLocation.Left), new(1, 1));
    }
}
