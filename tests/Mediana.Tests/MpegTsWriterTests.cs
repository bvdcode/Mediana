// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Containers.Avi;
using Mediana.Containers.MpegTs;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.IO;

using Mediana.Formats;

namespace Mediana.Tests
{
    public class MpegTsWriterTests
    {
        [Theory]
        [InlineData("avc-aac.mp4")]
        [InlineData("avc-tail.mov")]
        [InlineData("avc-cabac-8x8-2.mp4")]
        public async Task RealAvcAacRemuxPreservesEveryAccessUnitAndPtsDts(string file) =>
            await MpegTsTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp4"), file);

        [Theory]
        [InlineData("avc-aac.mp4")]
        [InlineData("avc-tail.mov")]
        [InlineData("avc-cabac-8x8-2.mp4")]
        public async Task RealMovieRemuxPreservesTranslatedDecodeOrderAndPresentationTimes(string file) =>
            await MpegTsTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp4"), file,
                Mp4TimestampMode.LinearMovie);

        [Theory]
        [InlineData("h264-annexb.avi", "avc.annex-b")]
        [InlineData("h264-avcc.avi", "avc.length-prefixed")]
        public async Task ReorderedAviCopiesCodedSlicesAndTimestampsToWholeAndSegmentedTransport(string file, string framing)
        {
            const int FramesPerGroup = 12;
            TimeBase clock = new(1, FramesPerGroup);
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Avi", file);
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory())
                .AddVideoDecoder(new H264AnnexBDecoderFactory()).AddVideoDecoder(new H264DecoderFactory())
                .AddContainerWriter(new MpegTsWriterFactory()).Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                EncodedStreamInfo stream = Assert.Single(reader.Streams);
                Assert.Equal(framing, stream.Format.PacketFraming);
                Assert.Equal(4 * FramesPerGroup, reader.GetPacketCount(0));
                List<(int Stream, byte[] Data, long Pts, long Dts)> expected = [];
                long decodeLead = 0;
                for (int index = 0; index < reader.GetPacketCount(0); index++)
                {
                    using MediaPacket packet = await reader.ReadPacketAtAsync(0, index);
                    MediaTimestamp pts = Assert.IsType<MediaTimestamp>(packet.PresentationTime);
                    MediaTimestamp dts = Assert.IsType<MediaTimestamp>(packet.DecodeTime);
                    Assert.Equal(reader.GetPacketTiming(0, index).DecodeTime, dts);
                    Assert.Equal(reader.GetDecodeTime(0, index), dts);
                    Assert.True(pts.CompareTo(dts) >= 0);
                    decodeLead = Math.Max(decodeLead, index - pts.Rescale(clock, TimestampRounding.NearestEven).Value);
                    expected.Add((packet.StreamIndex, packet.Data.ToArray(), MpegTsTestInput.Ticks(pts), MpegTsTestInput.Ticks(dts)));
                }
                Assert.True(decodeLead > 0);
                for (int index = 0; index < expected.Count; index++)
                {
                    Assert.Equal(MpegTsTestInput.Ticks(new(index - decodeLead, clock)), expected[index].Dts);
                }
                Assert.Equal(Enumerable.Range(0, expected.Count).Select(tick => MpegTsTestInput.Ticks(new(tick, clock))),
                    expected.Select(packet => packet.Pts).Order());

                using MemoryStream whole = new();
                MediaOperationProgress copied = await engine.RemuxAsync(source, whole, "mpegts", allocator);
                Assert.Equal(expected.Count, copied.Packets);
                MpegTsTestInput.Verify(whole.ToArray(), reader.Streams, expected);

                foreach (int segment in new[] { 2, 0, 3, 1 })
                {
                    int first = segment * FramesPerGroup;
                    MediaTimeRange window = new(new(first, clock), new(first + FramesPerGroup, clock));
                    PacketCopyRequest request = new(0, 0, PacketCopyAlignment.PresentationStarts);
                    await using MediaProcessingSession session = await engine.OpenProcessingAsync(reader, [request], allocator,
                        new() { Selection = window });
                    using MemoryStream destination = new();
                    await using IContainerWriter writer = engine.CreateContainerWriter("mpegts", destination, session.Streams, allocator);
                    await session.WriteAsync(writer);
                    MpegTsTestInput.Verify(destination.ToArray(), session.Streams, expected.GetRange(first, FramesPerGroup));
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task AudioOnlyProgramFillsClockGapsAndReleasesAllStorage()
        {
            MediaBufferAllocator allocator = new(1024);
            using MemoryStream destination = new();
            EncodedStreamInfo stream = Audio();
            List<(int Stream, byte[] Data, long Pts, long Dts)> expected = [];
            await using (MpegTsWriter writer = MpegTsWriter.Create(destination, [stream], allocator))
            {
                foreach (int milliseconds in new[] { 0, 1000 })
                {
                    using MediaPacket packet = Packet(allocator, milliseconds);
                    await writer.WritePacketAsync(packet);
                    expected.Add((7, [1, 2, 3], 90000 + milliseconds * 90, 90000 + milliseconds * 90));
                }
                await writer.CompleteAsync();
                await writer.CompleteAsync();
                Assert.Equal(0, allocator.AllocatedBytes);
            }
            MpegTsTestInput.Verify(destination.ToArray(), [stream], expected);
            Assert.True(destination.CanWrite);
        }

        [Fact]
        public async Task MissingOrUnorderedTimestampsFaultWriterAndReleaseWorkers()
        {
            MediaBufferAllocator allocator = new(1024);
            using MemoryStream destination = new();
            await using MpegTsWriter writer = MpegTsWriter.Create(destination, [Audio()], allocator);
            using MediaPacket packet = Packet(allocator, 10);
            await writer.WritePacketAsync(packet);
            long retained = allocator.AllocatedBytes - 207;
            await Assert.ThrowsAsync<InvalidDataException>(() => writer.WritePacketAsync(packet).AsTask());
            Assert.Equal(retained, allocator.AllocatedBytes);
            await Assert.ThrowsAsync<InvalidOperationException>(() => writer.CompleteAsync().AsTask());
        }

        [Fact]
        public async Task CancellationBeforeOutputFaultsWriterWithoutRetainingPacket()
        {
            MediaBufferAllocator allocator = new(1024);
            using MemoryStream destination = new();
            await using MpegTsWriter writer = MpegTsWriter.Create(destination, [Audio()], allocator);
            using MediaPacket packet = Packet(allocator, 0);
            await Assert.ThrowsAsync<OperationCanceledException>(() => writer.WritePacketAsync(packet, new CancellationToken(true)).AsTask());
            Assert.Empty(destination.ToArray());
            Assert.Equal(3, allocator.AllocatedBytes);
            Assert.Equal(new byte[] { 1, 2, 3 }, packet.Data.ToArray());
        }

        [Fact]
        public async Task EmptyCompletionAndUnsupportedConfigurationWriteNothing()
        {
            MediaBufferAllocator allocator = new(1024);
            using MemoryStream destination = new();
            Assert.Throws<NotSupportedException>(() => MpegTsWriter.Create(destination,
                [new EncodedStreamInfo(0, MediaKind.Audio, "opus", new EncodedStreamFormat("none", "opus", EncodedPacketBoundary.AccessUnit), new TimeBase(1, 48000))], allocator));
            Assert.Throws<MediaMemoryLimitException>(() => MpegTsWriter.Create(destination, [Audio()], new(206)));
            Assert.Equal(0, allocator.AllocatedBytes);
            await using MpegTsWriter writer = MpegTsWriter.Create(destination, [Audio()], allocator);
            await Assert.ThrowsAsync<InvalidOperationException>(() => writer.CompleteAsync().AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Empty(destination.ToArray());
        }

        private static EncodedStreamInfo Audio() => new(7, MediaKind.Audio, "aac", StreamFormats.Aac, new TimeBase(1, 1000), [0x11, 0x88]);

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public async Task PartialIoFailureFaultsWriterReleasesStorageAndKeepsBorrowedOutput(int write)
        {
            MediaBufferAllocator allocator = new(1024);
            using MpegTsTestOutput destination = new() { FailOnWrite = write };
            await using MpegTsWriter writer = MpegTsWriter.Create(destination, [Audio()], allocator);
            using MediaPacket packet = Packet(allocator, 0);
            if (write == 4)
            {
                await writer.WritePacketAsync(packet);
                using MediaPacket next = Packet(allocator, 1000);
                await Assert.ThrowsAsync<IOException>(() => writer.WritePacketAsync(next).AsTask());
            }
            else
            {
                await Assert.ThrowsAsync<IOException>(() => writer.WritePacketAsync(packet).AsTask());
            }
            Assert.Equal(3, allocator.AllocatedBytes);
            Assert.False(destination.WasDisposed);
            await Assert.ThrowsAsync<InvalidOperationException>(() => writer.CompleteAsync().AsTask());
            Assert.Equal(17, destination.Bytes.Length % 188);
        }

        [Fact]
        public async Task ConcurrentOperationsAreRejectedWithoutInterruptingTheActiveWrite()
        {
            MediaBufferAllocator allocator = new(1024);
            TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using MpegTsTestOutput destination = new() { Gate = gate };
            await using MpegTsWriter writer = MpegTsWriter.Create(destination, [Audio()], allocator);
            using MediaPacket packet = Packet(allocator, 0);
            Task pending = writer.WritePacketAsync(packet).AsTask();
            await destination.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAsync<InvalidOperationException>(() => writer.WritePacketAsync(packet).AsTask());
            await Assert.ThrowsAsync<InvalidOperationException>(() => writer.CompleteAsync().AsTask());
            Assert.Throws<InvalidOperationException>(() => writer.DisposeAsync());
            Assert.Throws<InvalidOperationException>(writer.CaptureSegmentState);
            gate.SetResult();
            await pending;
            await writer.CompleteAsync();
            Assert.Equal(3, allocator.AllocatedBytes);
            Assert.False(destination.WasDisposed);
        }

        [Fact]
        public async Task InFlightCancellationAndFramingAllocationFailureReleaseEveryWorker()
        {
            MediaBufferAllocator allocator = new(1024);
            using MpegTsTestOutput destination = new() { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            await using (MpegTsWriter writer = MpegTsWriter.Create(destination, [Audio()], allocator))
            using (MediaPacket packet = Packet(allocator, 0))
            using (CancellationTokenSource cancellation = new())
            {
                Task pending = writer.WritePacketAsync(packet, cancellation.Token).AsTask();
                await destination.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await cancellation.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
                Assert.Equal(3, allocator.AllocatedBytes);
                Assert.Equal(0, destination.Bytes.Length);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            MediaBufferAllocator small = new(210);
            using MemoryStream output = new();
            await using (MpegTsWriter writer = MpegTsWriter.Create(output, [Audio()], small))
            using (MediaPacket packet = Packet(small, 0))
            {
                await Assert.ThrowsAsync<MediaMemoryLimitException>(() => writer.WritePacketAsync(packet).AsTask());
                Assert.Equal(3, small.AllocatedBytes);
                Assert.Equal(0, output.Length);
            }
            Assert.Equal(0, small.AllocatedBytes);
        }

        [Fact]
        public async Task FailedCompletionCannotBeRetriedAsSuccessfulOutput()
        {
            MediaBufferAllocator allocator = new(1024);
            using MpegTsTestOutput destination = new() { FailOnFlush = true };
            await using MpegTsWriter writer = MpegTsWriter.Create(destination, [Audio()], allocator);
            using (MediaPacket packet = Packet(allocator, 0))
            {
                await writer.WritePacketAsync(packet);
            }
            await Assert.ThrowsAsync<IOException>(() => writer.CompleteAsync().AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
            await Assert.ThrowsAsync<InvalidOperationException>(() => writer.CompleteAsync().AsTask());
            Assert.False(destination.WasDisposed);
        }

        private static MediaPacket Packet(MediaBufferAllocator allocator, int milliseconds)
        {
            using WritableMediaBuffer storage = allocator.Allocate(3);
            new byte[] { 1, 2, 3 }.CopyTo(storage.Memory);
            using MediaBuffer buffer = storage.Publish();
            MediaTimestamp timestamp = new(milliseconds, new TimeBase(1, 1000));
            return new(7, buffer, timestamp, timestamp);
        }
    }
}
