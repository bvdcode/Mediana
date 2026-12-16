// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Core.Memory;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaCueExtentTests
    {
        [Fact]
        public async Task WindowIncludesPrerollAndSharedBoundaryClusterButNotTrailingCues()
        {
            byte[] info = Field(0x1549A966, [.. InfoFields, .. Float(0x4489, 5000)]);
            byte[] tracks = Field(0x1654AE6B, Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 1),
                .. Unsigned(0x83, 1), .. Field(0x86, "V_TEST"u8), .. Unsigned(0x23E383, 1000000000),
                .. Field(0xE0, [.. Unsigned(0xB0, 64), .. Unsigned(0xBA, 48)])]));
            byte[] first = Cluster(Unsigned(0xE7, 0), Block());
            byte[] shared = Cluster(Unsigned(0xE7, 1000), Block(), Block(timestamp: 1000), Block(timestamp: 2000));
            byte[] last = Cluster(Unsigned(0xE7, 4000), Block());
            int start = info.Length + tracks.Length;
            int middle = start + first.Length;
            byte[] cues = Field(0x1C53BB6B, [.. Cue(0, start), .. Cue(1000, middle, Unsigned(0xE7, 1000).Length), .. Cue(2000, middle),
                .. Cue(3000, middle), .. Cue(4000, middle + shared.Length)]);
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(Document(info, tracks, first, shared, last, cues));
            await using IContainerCueIndex index = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0);
            source.Reads.Clear();
            Assert.Equal(first.Length + shared.Length, index.GetByteExtent(0, 1)?.WindowBytes);
            Assert.Equal(first.Length + shared.Length, index.GetByteExtent(1, 2)?.WindowBytes);
            Assert.Equal(shared.Length, index.GetByteExtent(2, 3)?.WindowBytes);
            Assert.Equal(shared.Length + last.Length, index.GetByteExtent(4, index.Count)?.WindowBytes);
            Assert.Equal(first.Length + shared.Length + last.Length, index.GetByteExtent(0, index.Count)?.WindowBytes);
            Assert.InRange(index.GetByteExtent(0, 1)!.Value.MediaBytes, first.Length + 1, first.Length + shared.Length - 1);
            Assert.Equal(shared.Length, index.GetByteExtent(1, 2)?.MediaBytes);
            Assert.Equal(last.Length, index.GetByteExtent(4, index.Count)?.MediaBytes);
            Assert.Throws<ArgumentOutOfRangeException>(() => index.GetByteExtent(-1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => index.GetByteExtent(1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => index.GetByteExtent(1, index.Count + 1));
            Assert.Empty(source.Reads);
            await using (ContainerCueWindow window = await index.OpenWindowAsync(2, 3))
            {
                Assert.Equal(1, window.VideoPacketCount);
            }
            await index.DisposeAsync();
            Assert.Throws<ObjectDisposedException>(() => index.GetByteExtent(0, 1));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static byte[] Cue(ulong time, int offset, int? position = null) => Field(0xBB, [.. Unsigned(0xB3, time),
            .. Field(0xB7, [.. Unsigned(0xF7, 1), .. Unsigned(0xF1, (ulong)offset),
                .. position is int value ? Unsigned(0xF0, (ulong)value) : Array.Empty<byte>()])]);
    }
}
