// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class AutomaticHlsSessionTests
    {
        private static readonly MediaHlsOptions Transcode = new()
        {
            SegmentDuration = TimeSpan.FromMilliseconds(500),
            MaximumWidth = 32,
            BufferBudgetBytes = 32L * 1024 * 1024,
            BrowserCompatible = true
        };

        [Fact]
        public async Task MeasurementIsReplayedWithoutInputAndReleasedWithTheSession()
        {
            byte[] movie = await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4");
            using MemoryStream source = new(movie);
            MediaHlsSession session = await MediaFile.OpenHlsAsync(source, Transcode);
            await using (session)
            {
                Assert.Equal(Transcode.BufferBudgetBytes, session.BufferBudgetBytes);
                Assert.False(session.Plan.CopiesVideo);
                Assert.Equal(0, session.CachedSegmentBytes);
                await Assert.ThrowsAsync<ArgumentException>(() => session.CreateMasterPlaylistAsync("#bad").AsTask());
                Assert.Equal(0, session.CachedSegmentBytes);
                string playlist = await session.CreateMasterPlaylistAsync();
                Assert.True(session.CachedSegmentBytes > 0);
                Assert.InRange(session.AllocatedBufferBytes, session.CachedSegmentBytes, session.BufferBudgetBytes);
                await session.DetachInputAsync();
                Assert.True(source.CanRead);
                Assert.False(session.HasInput);
                Assert.Equal(playlist, await session.CreateMasterPlaylistAsync());
                using MemoryStream first = new();
                HlsMediaSegment segment = await session.WriteSegmentAsync(0, first);
                Assert.Equal(session.CachedSegmentBytes, first.Length);
                Assert.Equal(first.Length, segment.ByteLength);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WriteSegmentAsync(0, Stream.Null, new(true)).AsTask());
                await Assert.ThrowsAsync<InvalidOperationException>(() => session.WriteSegmentAsync(1, Stream.Null).AsTask());
                using MemoryStream invalid = new(movie, 1, movie.Length - 1);
                Assert.Throws<ArgumentException>(() => session.AttachInput(invalid));
                Assert.False(session.HasInput);
                using MemoryStream replacement = new(movie);
                session.AttachInput(replacement);
                Assert.Throws<InvalidOperationException>(() => session.AttachInput(source));
                Assert.Equal(first.ToArray(), await WriteAsync(session, 0));
                Assert.Equal(0, replacement.Position);
            }
            Assert.Equal(0, session.AllocatedBufferBytes);
            Assert.Equal(0, session.CachedSegmentBytes);
            Assert.Throws<ObjectDisposedException>(() => session.AttachInput(source));
        }

        [Fact]
        public async Task PreservesDecoderAcrossStreamsAndRestartsAfterSeekingOrCancellation()
        {
            byte[] movie = await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4");
            using MemoryStream original = new(movie);
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(original, Transcode);
            HlsVodSchedule plan = session.Plan;
            await session.DetachInputAsync();
            await original.DisposeAsync();
            foreach (int number in new[] { 0, 1, 2, session.SegmentCount - 1, 1, 2 })
            {
                using MemoryStream source = new([1, 2, .. movie]) { Position = 2 };
                session.AttachInput(source);
                Assert.Same(plan, session.Plan);
                if (number == 1)
                {
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                        session.WriteSegmentAsync(number, Stream.Null, new(true)).AsTask());
                }
                byte[] continued = await WriteAsync(session, number);
                await session.DetachInputAsync();
                Assert.Equal(2, source.Position);
                using MemoryStream independent = new(movie);
                await using MediaHlsSession fresh = await MediaFile.OpenHlsAsync(independent, Transcode);
                Assert.Equal(await WriteAsync(fresh, number), continued);
            }
        }

        [Fact]
        public async Task BufferLimitCoversInputAndEncoding()
        {
            using MemoryStream source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            await Assert.ThrowsAsync<MediaMemoryLimitException>(() => MediaFile.OpenHlsAsync(source,
                Transcode with { BufferBudgetBytes = 1024 }));
            Assert.True(source.CanRead);
            Assert.Equal(0, source.Position);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MediaFile.OpenHlsAsync(source,
                Transcode with { BufferBudgetBytes = 0 }));
        }

        [Fact]
        public async Task FailedMeasurementDoesNotCacheAPartialSegmentOrExceedTheLimit()
        {
            using MemoryStream source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            const long limit = 188;
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(source,
                Transcode with { MaximumSegmentBytes = limit });
            long baseline = session.AllocatedBufferBytes;
            await Assert.ThrowsAsync<InvalidDataException>(() => session.CreateMasterPlaylistAsync().AsTask());
            Assert.Equal(0, session.CachedSegmentBytes);
            Assert.Equal(baseline, session.AllocatedBufferBytes);
            using MemoryStream output = new();
            await Assert.ThrowsAsync<InvalidDataException>(() => session.WriteSegmentAsync(0, output).AsTask());
            Assert.InRange(output.Length, 0, limit);
            Assert.Equal(baseline, session.AllocatedBufferBytes);
        }

        [Fact]
        public async Task SparseCopyAcceptsBothLimitsAndNewInputHandles()
        {
            byte[] movie = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "avc-aac-attachment.mkv"));
            using MemoryStream original = new(movie);
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(original, new()
            {
                BrowserCompatible = true,
                MaximumSegmentBytes = 1024 * 1024,
                MaximumSegmentDuration = TimeSpan.FromSeconds(10)
            });
            Assert.IsType<HlsDeferredVodPlan>(session.Plan);
            Assert.True(session.Plan.CopiesVideo);
            Assert.True(session.Plan.CopiesAudio);
            Assert.True((await session.Plan.CheckSegmentSizesAsync()).GuaranteesFit);
            await session.CreateMasterPlaylistAsync();
            Assert.Equal(0, session.CachedSegmentBytes);
            byte[] segment = await WriteAsync(session, 0);
            await session.DetachInputAsync();
            await original.DisposeAsync();
            using MemoryStream replacement = new(movie);
            session.AttachInput(replacement);
            Assert.Equal(segment, await WriteAsync(session, 0));
        }

        private static async Task<byte[]> WriteAsync(MediaHlsSession session, int number)
        {
            using MemoryStream output = new();
            HlsMediaSegment segment = await session.WriteSegmentAsync(number, output);
            Assert.Equal(number, segment.Number);
            Assert.Equal(output.Length, segment.ByteLength);
            return output.ToArray();
        }
    }
}
