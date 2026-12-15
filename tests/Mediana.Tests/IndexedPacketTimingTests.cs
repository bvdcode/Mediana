// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Tests
{
    public class IndexedPacketTimingTests
    {
        [Theory]
        [InlineData("avc-aac.mp4", Mp4TimestampMode.LinearMovie)]
        [InlineData("avc-tail.mov", Mp4TimestampMode.LinearMovie)]
        [InlineData("fragment-signed.mp4", Mp4TimestampMode.Media)]
        [InlineData("fragment-signed.mp4", Mp4TimestampMode.LinearMovie)]
        [InlineData("fragment-hybrid.mp4", Mp4TimestampMode.LinearMovie)]
        public async Task PresentationSearchMatchesSortedPacketsAcrossClockBoundaries(string file, Mp4TimestampMode mode)
        {
            byte[] bytes = await Mp4TestData.ReadAsync(file);
            if (file == "avc-tail.mov")
            {
                bytes = Mp4EditTestData.Replace(bytes, true, (37, -1, 65536), (470, 1792, 65536));
            }
            await using TrackingRandomAccessSource source = new(bytes);
            await using IIndexedPresentationSearch reader = await Mp4Reader.OpenAsync(source,
                new MediaBufferAllocator(4 * 1024 * 1024), new() { TimestampMode = mode });
            source.Reads.Clear();
            foreach (EncodedStreamInfo stream in reader.Streams)
            {
                int id = stream.StreamIndex;
                MediaTimestamp[] times = Enumerable.Range(0, checked((int)reader.GetPacketCount(id)))
                    .Select(index => reader.GetPacketTiming(id, index).PresentationTime!.Value).Distinct().Order().ToArray();
                Assert.NotEmpty(times);
                for (int i = 0; i < times.Length; i++)
                {
                    MediaTimestamp time = times[i];
                    TimeBase halfTick = new(1, time.TimeBase.Denominator * 2);
                    Assert.Equal(time, reader.FindPacketTimeAtOrAfter(id, time));
                    Assert.Equal(time, reader.FindPacketTimeAtOrAfter(id, new(time.Value * 2 - 1, halfTick)));
                    MediaTimestamp? next = i + 1 < times.Length ? times[i + 1] : null;
                    Assert.Equal(next, reader.FindPacketTimeAtOrAfter(id, new(time.Value * 2 + 1, halfTick)));
                }
            }
            using CancellationTokenSource cancelled = new();
            await cancelled.CancelAsync();
            MediaTimestamp zero = new(0, new(1, 1));
            Assert.Throws<OperationCanceledException>(() => reader.FindPacketTimeAtOrAfter(0, zero, cancelled.Token));
            Assert.Throws<ArgumentOutOfRangeException>(() => reader.FindPacketTimeAtOrAfter(-1, zero));
            Assert.Empty(source.Reads);
            using MediaPacket? first = await reader.ReadPacketAsync();
            Assert.NotNull(first);
            Assert.Equal(reader.GetPacketTiming(first.StreamIndex, 0).PresentationTime, first.PresentationTime);
        }

        [Theory]
        [InlineData("FrameRate", "frame-rate-cfr.mp4")]
        [InlineData("FrameRate", "frame-rate-vfr.mp4")]
        [InlineData("FrameRate", "frame-rate-edited.mp4")]
        [InlineData("Matroska", "avc-aac-attachment.mkv")]
        public async Task ClockQueriesReadOnlyMetadataAndPreserveAllSequentialPacketCursors(string group, string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", group, file));
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(bytes);
            await using (IIndexedPacketTimingReader reader = group switch
            {
                "FrameRate" => await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie }),
                "Matroska" => await MatroskaReader.OpenAsync(source, allocator),
                _ => throw new ArgumentOutOfRangeException(nameof(group))
            })
            {
                source.Reads.Clear();
                foreach (EncodedStreamInfo stream in reader.Streams)
                {
                    for (long index = 0; index < reader.GetPacketCount(stream.StreamIndex); index++)
                    {
                        _ = reader.GetPacketTiming(stream.StreamIndex, index);
                    }
                }
                Assert.Empty(source.Reads);
                Dictionary<int, long> positions = reader.Streams.ToDictionary(stream => stream.StreamIndex, _ => 0L);
                while (true)
                {
                    using MediaPacket? packet = await reader.ReadPacketAsync();
                    if (packet is null) { break; }
                    ContainerPacketTiming timing = reader.GetPacketTiming(packet.StreamIndex, positions[packet.StreamIndex]++);
                    Assert.Equal(timing.PresentationTime, packet.PresentationTime);
                    Assert.Equal(timing.DecodeTime, packet.DecodeTime);
                    Assert.Equal(timing.Duration, packet.Duration);
                    Assert.Equal(timing.IsKeyFrame, packet.IsKeyFrame);
                }
                Assert.All(reader.Streams, stream => Assert.Equal(reader.GetPacketCount(stream.StreamIndex), positions[stream.StreamIndex]));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

    }
}
