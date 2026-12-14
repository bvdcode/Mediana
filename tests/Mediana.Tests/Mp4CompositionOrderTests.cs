// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Containers.Mp4;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class Mp4CompositionOrderTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ReorderedConstantRateVideoNeedsNoAdditionalIndexStorage(bool signed)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "FrameRate", "frame-rate-cfr.mp4");
            byte[] bytes = await File.ReadAllBytesAsync(path);
            if (signed)
            {
                Mp4TestData.ShiftCompositionOffsets(bytes, 1, -90000);
            }
            const int capacity = 1024 * 1024;
            MediaBufferAllocator allocator = new(capacity);
            TrackingRandomAccessSource source = new(bytes);
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            using WritableMediaBuffer occupied = allocator.Allocate(checked(capacity - (int)allocator.AllocatedBytes));
            int reads = source.Reads.Count;
            for (int i = reader.Tracks[0].SampleCount - 1; i >= 0; i--)
            {
                Assert.Equal(reader.GetSampleInfo(0, i).Duration, reader.GetPresentationDuration(0, i));
            }
            Assert.Equal(reads, source.Reads.Count);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(12)]
        [InlineData(63)]
        public void ConsecutiveRunsCanFillTheEntireWindow(int count)
        {
            const int step = 25;
            Mp4Table composition = Table((1000, 0), (1, count * step), (count, -step), (3000, 0));
            Assert.True(Mp4CompositionOrder.PreservesDurations(composition, true, step, default));
            Assert.False(Mp4CompositionOrder.PreservesDurations(composition, true, step + 1, default));
        }

        [Fact]
        public void GapsOverlapsAndWiderReorderingRequireTheFullCalculation()
        {
            Assert.False(Preserves((1, 0), (1, 1)));
            Assert.False(Preserves((1, 0), (1, -1)));
            Assert.False(Preserves((1, 0), (1, 1), (2, -1)));
            Assert.False(Preserves((1, 0), (1, 64), (64, -1)));
            Assert.False(Preserves((1, 0), (1, 1), (64, -1)));
            Assert.False(Mp4CompositionOrder.PreservesDurations(Table((1, 0), (1, 0)), false, 0, default));
        }

        [Fact]
        public void ShortPermutationsAgreeWithAnIndependentSortedTimeline()
        {
            Random random = new(317);
            for (int trial = 0; trial < 500; trial++)
            {
                int[] order = Enumerable.Range(0, random.Next(3, 65)).ToArray();
                random.Shuffle(order.AsSpan(1));
                if (trial % 2 == 0)
                {
                    order[random.Next(1, order.Length)] = random.Next(order.Length + 1);
                }
                bool contiguous = order.Order().SequenceEqual(Enumerable.Range(0, order.Length));
                Assert.Equal(contiguous, Preserves(order.Select((value, index) => (1, value - index)).ToArray()));
            }
        }

        private static bool Preserves(params (int Count, int Offset)[] runs) =>
            Mp4CompositionOrder.PreservesDurations(Table(runs), true, 1, default);

        private static Mp4Table Table(params (int Count, int Offset)[] runs)
        {
            byte[] bytes = new byte[8 + 8 * runs.Length];
            bytes[0] = 1;
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), runs.Length);
            for (int i = 0; i < runs.Length; i++)
            {
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8 + i * 8), runs[i].Count);
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(12 + i * 8), runs[i].Offset);
            }
            return new Mp4Table(bytes, 8, 1);
        }
    }
}
