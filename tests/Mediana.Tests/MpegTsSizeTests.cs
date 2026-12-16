// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Tests
{
    public class MpegTsSizeTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task BoundsIncludeTableCyclesClockGapsAndVariableFrameLengths(bool indexed)
        {
            byte[] header = [0xff, 0xfd, 0x84, 0];
            MediaBufferAllocator allocator = new(65536);
            TimeBase clock = new(1, 1000);
            EncodedStreamInfo stream = new(3, MediaKind.Audio, "mp2", StreamFormats.Mp2, clock, header);
            MpegTsSizeEstimator estimate = new([stream], allocator, indexedSegment: indexed);
            Assert.Null(estimate.Estimate().MaximumBytes);
            using MemoryStream output = new();
            await using MpegTsWriter writer = indexed
                ? MpegTsWriter.CreateIndexedSegment(output, [stream], allocator)
                : MpegTsWriter.Create(output, [stream], allocator);
            long payload = 0;
            for (int i = 0; i < 32; i++)
            {
                header[2] = (byte)(0x44 + (i % 9) * 16);
                int bytes = Mp2FrameHeader.Read(header).FrameBytes;
                payload += bytes;
                MediaTimestamp time = new(i * 24 + i / 8 * 2000, clock);
                estimate.AddPacket(3, bytes, time);
                using WritableMediaBuffer buffer = allocator.Allocate(bytes);
                header.CopyTo(buffer.Span);
                using MediaBuffer data = buffer.Publish();
                using MediaPacket packet = new(3, data, time, time);
                if (indexed && i == 31) { await writer.WriteFinalPacketAsync(packet); }
                else { await writer.WritePacketAsync(packet); }
            }
            await writer.CompleteAsync();
            long bound = Assert.IsType<long>(estimate.Estimate().MaximumBytes);
            Assert.True(bound >= output.Length);
            MpegTsSizeEstimator total = new([stream], allocator, indexedSegment: indexed);
            total.AddPacketTotals(3, 32, payload, new(0, clock), new(31 * 24 + 6000, clock));
            Assert.True(total.Estimate().MaximumBytes >= bound);
            total.Reset();
            total.AddPacketTotals(3, 20000000, 1L << 33, new(0, clock), new(100000, clock));
            Assert.True(total.Estimate().MaximumBytes > 1L << 33);
            Assert.Throws<ArgumentOutOfRangeException>(() => total.AddPacketTotals(3, 0, payload, new(0, clock), new(1, clock)));
            Assert.Throws<ArgumentOutOfRangeException>(() => total.AddPacketTotals(3, 1, -1, new(0, clock), new(1, clock)));
            Assert.Throws<ArgumentOutOfRangeException>(() => total.AddPacketTotals(3, 1, 1, new(1, clock), new(0, clock)));
            Assert.True(estimate.Estimate().GuaranteesFit(bound));
            Assert.False(estimate.Estimate().GuaranteesFit(bound - 1));
            estimate.AddPacket(3, null, new(7000, clock));
            Assert.False(estimate.Estimate().GuaranteesFit(long.MaxValue));
            Assert.Null(estimate.Estimate().MaximumBytes);
            estimate.Reset();
            estimate.AddPacket(3, 384, new(0, clock));
            MpegTsSizeEstimator fresh = new([stream], allocator, indexedSegment: indexed);
            fresh.AddPacket(3, 384, new(0, clock));
            Assert.Equal(fresh.Estimate(), estimate.Estimate());
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
