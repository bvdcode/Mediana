// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class MatroskaAudioIndexReadTests
    {
        [Theory]
        [InlineData("Matroska", "opus-mono.webm")]
        [InlineData("Matroska", "vorbis-mono.webm")]
        [InlineData("Matroska", "flac-offset.mka")]
        [InlineData("Matroska", "mp3-padding.mka")]
        [InlineData("Dts", "stereo.mkv")]
        public async Task BlockHeadersSupplyAudioTimingWithoutRevisitingPacketOffsets(string directory, string name)
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", directory, name));
            await VerifyUnlacedReadsAsync(input);
        }

        internal static async Task VerifyUnlacedReadsAsync(byte[] input)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(input);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                int stream = reader.Streams.Single(track => track.Kind == MediaKind.Audio).StreamIndex;
                long count = reader.GetPacketCount(stream);
                Assert.True(count > 1);
                HashSet<long> openingOffsets = source.Reads.Select(read => read.Offset).ToHashSet();
                source.Reads.Clear();
                for (long i = count - 1; i >= 0; i--)
                {
                    Assert.NotNull(reader.GetPacketTiming(stream, i).Duration);
                    Assert.NotNull(reader.GetPresentationDuration(stream, i));
                }
                Assert.Empty(source.Reads);
                for (long i = 0; i < count; i++)
                {
                    using MediaPacket packet = await reader.ReadPacketAtAsync(stream, i);
                    (long offset, int length) = Assert.Single(source.Reads);
                    Assert.Equal(packet.Data.Length, length);
                    Assert.DoesNotContain(offset, openingOffsets);
                    source.Reads.Clear();
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
