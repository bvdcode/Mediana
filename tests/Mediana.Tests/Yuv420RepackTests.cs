// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class Yuv420RepackTests
    {
        [Theory]
        [InlineData(1, 1, VideoScanMode.Progressive)]
        [InlineData(131, 7, VideoScanMode.Progressive)]
        [InlineData(128, 6, VideoScanMode.TopFieldFirst)]
        [InlineData(67, 5, VideoScanMode.BottomFieldFirst)]
        public void PreservesSamplesTimingAndFieldsIncludingPaddedRows(int width, int height, VideoScanMode scan)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            foreach ((VideoPixelFormat paired, VideoPixelFormat planar, int depth) in new[]
            {
                (VideoPixelFormat.Nv12, VideoPixelFormat.Yuv420P8, 8),
                (VideoPixelFormat.Nv21, VideoPixelFormat.Yuv420P8, 8),
                (VideoPixelFormat.P010, VideoPixelFormat.Yuv420P10, 10),
                (VideoPixelFormat.P016, VideoPixelFormat.Yuv420P16, 16)
            })
            {
                VideoFormat format = new(width, height, paired, new(Matrix: MatrixCoefficients.Bt709,
                    Range: ColorRange.Limited, ChromaLocation: ChromaLocation.Left), new(4, 3), null, scan);
                using VideoFrame source = Input(format, allocator, depth);
                Yuv420Repack split = new(format, planar, allocator);
                using VideoFrame output = split.Apply(source);
                Assert.Equal(format.Color, output.Format.Color);
                Assert.Equal(format.SampleAspectRatio, output.Format.SampleAspectRatio);
                Assert.Equal(scan, output.Format.ScanMode);
                Assert.Equal(source.Timestamp, output.Timestamp);
                Assert.Equal(source.Duration, output.Duration);
                for (int plane = 0; plane < 3; plane++)
                {
                    for (int y = 0; y < output.Planes[plane].Height; y++)
                    {
                        ReadOnlySpan<byte> row = output.GetRow(plane, y);
                        for (int x = 0; x < row.Length / planar.Planes[plane].BytesPerElement; x++)
                        {
                            int index = plane == 0 ? x : x * 2 + (paired == VideoPixelFormat.Nv21 ? 2 - plane : plane - 1);
                            int expected = Sample(index, y, depth);
                            int actual = depth == 8 ? row[x] : MemoryMarshal.Cast<byte, ushort>(row)[x];
                            Assert.Equal(expected, actual);
                        }
                    }
                }
                Yuv420Repack join = new(output.Format, paired, allocator);
                using VideoFrame roundTrip = join.Apply(output);
                for (int plane = 0; plane < 2; plane++)
                {
                    for (int y = 0; y < source.Planes[plane].Height; y++)
                    {
                        byte[] expected = source.GetRow(plane, y).ToArray();
                        if (depth == 10)
                        {
                            for (int i = 0; i < expected.Length; i += 2) { expected[i] &= 0xc0; }
                        }
                        Assert.Equal(expected, roundTrip.GetRow(plane, y).ToArray());
                    }
                }
                using VideoPreparationSequence sequence = new(format, VideoDisplayMatrix.Identity, allocator);
                using VideoFrame prepared = sequence.Apply(source);
                using VideoFrame reference = sequence.Apply(output);
                Assert.Equal(reference.Data.ToArray(), prepared.Data.ToArray());
                if (depth == 8)
                {
                    int stride = width * 3 + 5;
                    byte[] expected = new byte[stride * height];
                    byte[] actual = new byte[expected.Length];
                    PackedRgbWriter.Write(output, expected, stride, PackedRgbLayout.Bgr24);
                    PackedRgbWriter.Write(source, actual, stride, PackedRgbLayout.Bgr24);
                    Assert.Equal(expected, actual);
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void ContiguousPlanesWithIndependentOffsetsMatchCancellableBatches()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            VideoFormat format = new(321, 437, VideoPixelFormat.Nv21);
            PlaneLayout[] planes = format.CreateTightLayout();
            planes[0] = planes[0] with { Offset = 5 };
            planes[1] = planes[1] with { Offset = planes[1].Offset + 27 };
            using WritableMediaBuffer source = allocator.Allocate(checked((int)planes[^1].EndOffset));
            new Random(781).NextBytes(source.Span);
            using MediaBuffer data = source.Publish();
            using VideoFrame frame = new(format, data, planes);
            Yuv420Repack split = new(format, VideoPixelFormat.Yuv420P8, allocator);
            using CancellationTokenSource cancellation = new();
            using VideoFrame one = split.Apply(frame);
            using VideoFrame batches = split.Apply(frame, cancellation.Token);
            Assert.True(one.Data.Span.SequenceEqual(batches.Data.Span));
            Yuv420Repack join = new(one.Format, format.PixelFormat, allocator);
            using VideoFrame result = join.Apply(batches, cancellation.Token);
            for (int plane = 0; plane < 2; plane++)
            {
                for (int y = 0; y < planes[plane].Height; y++)
                {
                    Assert.True(frame.GetRow(plane, y).SequenceEqual(result.GetRow(plane, y)));
                }
            }
        }

        [Fact]
        public void CallerStorageRequiresNoLeaseAndFailedConversionsReturnTheirBuffer()
        {
            MediaBufferAllocator allocator = new(4096);
            VideoFormat format = new(11, 5, VideoPixelFormat.Nv12);
            using VideoFrame source = Input(format, allocator, 8);
            MediaBufferAllocator tiny = new(1);
            Yuv420Repack split = new(format, VideoPixelFormat.Yuv420P8, tiny);
            Assert.Throws<MediaMemoryLimitException>(() => split.Apply(source));
            Assert.ThrowsAny<OperationCanceledException>(() => split.Apply(source, new CancellationToken(true)));
            byte[] buffer = new byte[split.OutputFormat.CreateTightLayout()[^1].EndOffset + 1];
            buffer[^1] = 99;
            split.Write(source, buffer);
            Assert.Equal(99, buffer[^1]);
            Assert.Equal(0, tiny.AllocatedBytes);
            Assert.Throws<ArgumentException>(() => split.Write(source, buffer.AsSpan(2)));
            Assert.Throws<NotSupportedException>(() => new Yuv420Repack(format, VideoPixelFormat.Yuv420P10, allocator));
            VideoFormat invalid = new(2, 2, VideoPixelFormat.Yuv420P10);
            using WritableMediaBuffer storage = allocator.Allocate(12);
            storage.Span.Clear();
            MemoryMarshal.Cast<byte, ushort>(storage.Span)[^1] = 1024;
            using MediaBuffer data = storage.Publish();
            using VideoFrame frame = new(invalid, data, invalid.CreateTightLayout());
            long baseline = allocator.AllocatedBytes;
            Assert.Throws<InvalidDataException>(() => new Yuv420Repack(invalid, VideoPixelFormat.P010, allocator).Apply(frame));
            Assert.Equal(baseline, allocator.AllocatedBytes);
        }

        private static int Sample(int x, int y, int depth) => (x * 1471 + y * 241 + 73) & ((1 << depth) - 1);

        private static VideoFrame Input(VideoFormat format, MediaBufferAllocator allocator, int depth)
        {
            PlaneLayout[] planes = format.CreateTightLayout();
            int offset = 7;
            for (int i = 0; i < planes.Length; i++)
            {
                planes[i] = planes[i] with { Offset = offset, Stride = planes[i].Stride + 5 };
                offset = checked((int)planes[i].EndOffset + 3);
            }
            using WritableMediaBuffer writable = allocator.Allocate(offset);
            writable.Span.Fill(0xcc);
            foreach (PlaneLayout plane in planes)
            {
                for (int y = 0; y < plane.Height; y++)
                {
                    Span<byte> row = writable.Span.Slice(plane.Offset + y * plane.Stride, plane.RowBytes);
                    for (int x = 0; x < row.Length; x++)
                    {
                        if (depth == 8) { row[x] = (byte)Sample(x, y, depth); }
                        else
                        {
                            int sample = Sample(x / 2, y, depth);
                            if (depth == 10) { sample = sample << 6 | 63; }
                            BinaryPrimitives.WriteUInt16LittleEndian(row[x..], (ushort)sample);
                            x++;
                        }
                    }
                }
            }
            using MediaBuffer data = writable.Publish();
            return new(format, data, planes, new(7, new(1, 25)), new(1, new(1, 25)));
        }
    }
}
