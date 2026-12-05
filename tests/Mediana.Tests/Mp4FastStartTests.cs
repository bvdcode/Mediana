// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Mp4;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class Mp4FastStartTests
    {
        [Theory]
        [InlineData("avc-aac.mp4")]
        [InlineData("avc-tail.mov")]
        public async Task CopyPreservesEverySampleAndIsIdempotent(string file)
        {
            byte[] original = await Mp4TestData.ReadAsync(file);
            MediaBufferAllocator allocator = new(4 << 20);
            await using TrackingRandomAccessSource source = new(original, 89);
            using MemoryStream output = new();
            await Mp4FastStart.CopyAsync(source, output, allocator);
            byte[] moved = output.ToArray();
            Assert.True(Mp4TestData.PayloadOffset(moved, "moov") < Mp4TestData.PayloadOffset(moved, "mdat"));
            await using TrackingRandomAccessSource result = new(moved);
            using MemoryStream again = new();
            await Mp4FastStart.CopyAsync(result, again, allocator);
            Assert.Equal(moved, again.ToArray());
            Assert.Equal(0, allocator.AllocatedBytes);

            await using Mp4Reader input = await Mp4Reader.OpenAsync(source, allocator);
            await using Mp4Reader actual = await Mp4Reader.OpenAsync(result, allocator);
            Assert.Equal(input.Streams.Count, actual.Streams.Count);
            foreach (Mp4TrackInfo track in input.Tracks)
            {
                int stream = track.Stream.StreamIndex;
                Assert.Equal(input.GetPacketCount(stream), actual.GetPacketCount(stream));
                for (int i = 0; i < track.SampleCount; i++)
                {
                    Mp4SampleInfo before = input.GetSampleInfo(stream, i);
                    Mp4SampleInfo after = actual.GetSampleInfo(stream, i);
                    Assert.Equal(before with { Offset = after.Offset }, after);
                    Assert.True(original.AsSpan((int)before.Offset, before.Size).SequenceEqual(moved.AsSpan((int)after.Offset, after.Size)));
                }
            }
        }
    }
}
