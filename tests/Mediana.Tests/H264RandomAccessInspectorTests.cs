// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Tests
{
    public class H264RandomAccessInspectorTests
    {
        [Theory]
        [InlineData("Mp4", "avc-aac.mp4")]
        [InlineData("Matroska", "avc-aac-attachment.mkv")]
        public async Task IndexedInspectionMatchesCompletePacketsAndReadsLess(string directory, string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", directory, file));
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory())
                .AddContainer(new MatroskaReaderFactory()).AddVideoDecoder(new H264DecoderFactory()).Build();
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(bytes);
            await using ContainerSession container = await engine.OpenContainerAsync(source, allocator, new());
            int stream = container.Streams.Single(item => item.Kind == MediaKind.Video).StreamIndex;
            H264RandomAccessInspector inspector = new(container.Streams.Single(item => item.StreamIndex == stream));
            long headerBytes = 0, fullBytes = 0;
            int independent = 0, dependent = 0;
            for (long index = 0; index < container.GetPacketCount(stream); index++)
            {
                source.Reads.Clear();
                RandomAccessInspection inspection = await engine.InspectRandomAccessAsync(container, stream, index);
                (long Offset, int Length)[] ranges = source.Reads.ToArray();
                source.Reads.Clear();
                using MediaPacket original = await container.ReadPacketAtAsync(stream, index);
                (long start, int length) = Assert.Single(source.Reads);
                Assert.Equal(original.Data.Length, length);
                foreach ((long offset, int count) in ranges)
                {
                    Assert.InRange(offset, start, start + length - count);
                    headerBytes += count;
                }
                fullBytes += length;
                if (inspector.IsIdr(original))
                {
                    Assert.Equal(RandomAccessInspection.Independent, inspection);
                    independent++;
                }
                else
                {
                    Assert.Equal(RandomAccessInspection.NotIndependent, inspection);
                    dependent++;
                }
            }
            Assert.True(independent > 0 && dependent > 0);
            Assert.True(headerBytes < fullBytes, $"Ranged reads: {headerBytes}; complete packet reads: {fullBytes}.");
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.InspectRandomAccessAsync(container, stream, 0, new(true)));
        }

        [Fact]
        public async Task InspectionJumpsOverSlicePayloadAndRejectsUnprovenBoundaries()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("avc-aac.mp4"));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            EncodedStreamInfo stream = reader.Streams[0];
            H264RandomAccessInspector inspector = new(stream);
            using MediaPacket original = await reader.ReadPacketAtAsync(0, 0);
            byte[] packet = original.Data.ToArray();
            int offset = 0;
            while ((packet[offset + 4] & 31) != 5)
            {
                offset += 4 + BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(offset));
            }
            int sliceSize = BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(offset));
            int nextNal = offset + 4 + sliceSize;
            const int extraBytes = 128 * 1024;
            byte[] padded = new byte[packet.Length + extraBytes + 5];
            packet.AsSpan(0, nextNal).CopyTo(padded);
            padded.AsSpan(nextNal, extraBytes).Fill(0x55);
            packet.AsSpan(nextNal).CopyTo(padded.AsSpan(nextNal + extraBytes));
            BinaryPrimitives.WriteInt32BigEndian(padded.AsSpan(offset), sliceSize + extraBytes);
            BinaryPrimitives.WriteInt32BigEndian(padded.AsSpan(padded.Length - 5), 1);
            padded[^1] = 0x0a;

            List<(int Offset, int Length)> reads = [];
            Assert.Equal(RandomAccessInspection.Independent, await inspector.InspectAsync(padded.Length, ReadAsync, allocator));
            Assert.True(reads.Sum(read => read.Length) < padded.Length / 20);
            Assert.Contains(reads, read => read.Offset >= nextNal + extraBytes);

            reads.Clear();
            padded[^1] = 0x65;
            Assert.Equal(RandomAccessInspection.Inconclusive, await inspector.InspectAsync(padded.Length, ReadAsync, allocator));
            padded[^1] = 0x0a;
            BinaryPrimitives.WriteInt32BigEndian(padded.AsSpan(offset), padded.Length);
            Assert.Equal(RandomAccessInspection.Inconclusive, await inspector.InspectAsync(padded.Length, ReadAsync, allocator));

            ValueTask ReadAsync(int position, Memory<byte> destination, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                reads.Add((position, destination.Length));
                padded.AsMemory(position, destination.Length).CopyTo(destination);
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task Avc3InspectionRequiresParameterSetsForTheInspectedPicture()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            byte[] bytes = await Mp4TestData.ReadAsync("avc-aac.mp4");
            int configuration = bytes.AsSpan().IndexOf("avcC"u8);
            Assert.True(configuration >= 0);
            int entry = bytes.AsSpan(0, configuration).LastIndexOf("avc1"u8);
            Assert.True(entry >= 0);
            "avc3"u8.CopyTo(bytes.AsSpan(entry));
            await using TrackingRandomAccessSource source = new(bytes);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory())
                .AddVideoDecoder(new H264DecoderFactory()).Build();
            await using ContainerSession container = await engine.OpenContainerAsync(source, allocator, new());
            Assert.Equal(0x33637661u, container.Streams[0].CodecFourCc);
            Assert.Equal(RandomAccessInspection.Inconclusive, await engine.InspectRandomAccessAsync(container, 0, 0));
        }

        [Theory]
        [InlineData("avc-aac.mp4", 2)]
        [InlineData("avc-tail.mov", 2)]
        [InlineData("avc-cabac-8x8-2.mp4", 1)]
        public async Task RealIdrPicturesMatchContainerCandidatesAndIgnoreFalseKeyFlags(string file, int expected)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync(file));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            H264RandomAccessInspector inspector = new(reader.Streams[0]);
            int count = 0;
            for (int sample = reader.Tracks[0].SampleCount - 1; sample >= 0; sample--)
            {
                Mp4SampleInfo info = reader.GetSampleInfo(0, sample);
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, sample);
                using MediaBuffer data = Copy(packet.Data.Span, allocator);
                using MediaPacket wrongFlag = new(0, data, isKeyFrame: !info.IsSync);
                Assert.Equal(info.IsSync, inspector.IsIdr(wrongFlag));
                count += inspector.IsIdr(packet) ? 1 : 0;
            }
            Assert.Equal(expected, count);
        }

        [Fact]
        public async Task InvalidIdrHeadersAndDuplicateSlicesAreRejected()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("avc-tail.mov"));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            H264RandomAccessInspector inspector = new(reader.Streams[0]);
            foreach (byte[] bytes in new[] { H264AccessUnitTests.Packet([0x65]), H264AccessUnitTests.Packet([0x05, 0x88]),
                H264AccessUnitTests.Packet([0x65, 0x88], [0x65, 0x88]) })
            {
                using MediaBuffer data = Copy(bytes, allocator);
                using MediaPacket packet = new(0, data);
                Assert.Throws<InvalidDataException>(() => inspector.IsIdr(packet));
            }
        }

        [Fact]
        public async Task CancellationLimitsAndWrongStreamsAreExplicit()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync());
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            Assert.Throws<NotSupportedException>(() => new H264RandomAccessInspector(reader.Streams[1]));
            Assert.Throws<NotSupportedException>(() => new H264RandomAccessInspector(reader.Streams[0], new() { MaxConfigurationBytes = 1 }));
            H264RandomAccessInspector inspector = new(reader.Streams[0]);
            using MediaPacket first = await reader.ReadPacketAtAsync(0, 0);
            Assert.Throws<OperationCanceledException>(() => inspector.IsIdr(first, new(true)));
            using MediaBuffer data = Copy(first.Data.Span, allocator);
            using MediaPacket other = new(1, data);
            Assert.Throws<ArgumentException>(() => inspector.IsIdr(other));
            Assert.Throws<NotSupportedException>(() =>
                new H264RandomAccessInspector(reader.Streams[0], new() { MaxNalsPerPacket = 1 }).IsIdr(first));
        }

        private static MediaBuffer Copy(ReadOnlySpan<byte> bytes, MediaBufferAllocator allocator)
        {
            using WritableMediaBuffer writable = allocator.Allocate(bytes.Length);
            bytes.CopyTo(writable.Memory.Span);
            return writable.Publish();
        }
    }
}
