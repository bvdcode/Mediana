// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers.Avi;
using Mediana.Containers.MpegTs;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class IndexedVideoContinuationTests
    {
        [Theory]
        [InlineData("h264-annexb.avi")]
        [InlineData("h264-avcc.avi")]
        public async Task AdjacentWindowsKeepDecoderReferencesAndReplayTheBoundaryFrame(string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Avi", file));
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory())
                .AddVideoDecoder(new H264DecoderFactory()).AddVideoDecoder(new H264AnnexBDecoderFactory())
                .AddContainerWriter(new MpegTsWriterFactory()).Build();
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(bytes);
            await using TrackingRandomAccessSource reference = new(bytes);
            await using ContainerSession cold = await engine.OpenContainerAsync(reference);
            await using (ContainerSession container = await engine.OpenContainerAsync(source, allocator, new()))
            {
                using VideoSegmentPlan plan = container.PlanVideoSegments(0, new(3, new(1, 12)), allocator);
                long indexBytes = allocator.AllocatedBytes;
                source.Reads.Clear();
                await EncodeAsync(container, plan[0], 48, true);
                (long Offset, int Length)[] opening = [.. source.Reads];
                source.Reads.Clear();
                reference.Reads.Clear();
                byte[] jumped = await EncodeAsync(container, plan[2], 32, true);
                Assert.Equal(await EncodeAsync(cold, plan[2], 32, false), jumped);
                Assert.NotEmpty(opening);
                Assert.NotEmpty(source.Reads);
                Assert.Equal(reference.Reads, opening.Concat(source.Reads));

                foreach (int number in new[] { 0, 1, 2, 13, 1, 2, plan.Count - 1 })
                {
                    int width = number % 2 == 0 ? 48 : 32;
                    source.Reads.Clear();
                    reference.Reads.Clear();
                    byte[] expected = await EncodeAsync(cold, plan[number], width, false);
                    byte[] actual = await EncodeAsync(container, plan[number], width, true);
                    Assert.Equal(expected, actual);
                    if (number == 2)
                    {
                        Assert.True(source.Reads.Sum(read => read.Length) < reference.Reads.Sum(read => read.Length));
                    }
                    if (number == 13)
                    {
                        Assert.True(source.Reads.Sum(read => read.Length) < reference.Reads.Sum(read => read.Length),
                            $"actual={source.Reads.Sum(read => read.Length)} reference={reference.Reads.Sum(read => read.Length)}");
                    }
                }
                Assert.Equal(indexBytes, allocator.AllocatedBytes);

                await EncodeAsync(container, plan[0], 48, true);
                Assert.True(allocator.AllocatedBytes > indexBytes);
                using CancellationTokenSource cancel = new();
                source.AfterRead = cancel.Cancel;
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => EncodeAsync(container, plan[1], 32, true, cancel.Token));
                source.AfterRead = null;
                Assert.Equal(indexBytes, allocator.AllocatedBytes);
                Assert.Equal(await EncodeAsync(cold, plan[1], 32, false), await EncodeAsync(container, plan[1], 32, true));

                MediaOpenOptions limits = new() { MaxFrameReads = 5 };
                for (int number = 0; number < 3; number++)
                {
                    await EncodeAsync(container, plan[number], 48, true, limits: limits);
                }
                await Assert.ThrowsAsync<InvalidOperationException>(() => EncodeAsync(container, plan[2], 48, true, limits: limits));
                Assert.Equal(indexBytes, allocator.AllocatedBytes);
                await EncodeAsync(container, plan[0], 48, true, limits: limits);
                await Assert.ThrowsAsync<InvalidOperationException>(() => EncodeAsync(container, plan[2], 48, true, limits: limits));
                Assert.Equal(indexBytes, allocator.AllocatedBytes);
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            async Task<byte[]> EncodeAsync(ContainerSession input, MediaTimeRange range, int width, bool reuse,
                CancellationToken token = default, MediaOpenOptions? limits = null)
            {
                MediaTrackRequest[] tracks = [new VideoEncodingRequest(0, 0, new H264EncoderFactory(),
                    new() { MaximumWidth = width }, outputTimeBase: range.Start.TimeBase,
                    intervalAlignment: VideoIntervalAlignment.CompleteFrames) { OverlapPreparation = true }];
                using MemoryStream output = new();
                await engine.ProcessIndexedAsync(input, output, "mpegts", tracks, allocator,
                    new() { Selection = range, ReuseVideoDecoder = reuse, Input = limits ?? new() }, token);
                return output.ToArray();
            }
        }
    }
}
