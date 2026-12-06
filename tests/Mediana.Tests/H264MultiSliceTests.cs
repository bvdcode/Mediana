// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    public class H264MultiSliceTests
    {
        [Theory]
        [InlineData("avc-multislice-cavlc", 5)]
        [InlineData("avc-multislice-cabac", 5)]
        [InlineData("avc-multislice-cabac-sliced", 3)]
        public async Task EveryReconstructedAndPublicSessionPixelMatchesIndependentDecoding(string name, int slices) =>
            await H264MultiSliceTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp4"), name, slices);

        [Fact]
        public async Task ProgressiveRowSlicesPreserveFilteredPixelsAndPresentationClocks()
        {
            string[] expected =
            [
                "6f472857213fc6192d8565aaf89b3e6ee613e8076aff57c8fc0dd87bbd2eaf79",
                "ca4ac6582c7ca0a168b7610ff0732909a0b2ec5904f3b88272cf9441e8849800",
                "b9e65da00ff8edb2c83d55e9560db096f3a92cb661b063d2b3eae4b4e8141706",
                "e9a584bf36823f1e48d14630c4bc02913b1ce00ea875178df731f053e04b771f",
                "83036b011a051bab2ebcfa62a2f289bd59bc9e9aa16214c281e1916c2bcf4d7b",
                "c47c5e9e4b019cd7e1cb952034d13dffde743cff82e964a0c431a5824c2384fc"
            ];
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                .AddVideoDecoder(new H264DecoderFactory()).Build();
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Mp4TestData.PathFor("avc-progressive-row-slices.mp4")));
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                for (int index = 0; index < expected.Length; index++)
                {
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                    Assert.Equal(0, frame.Timestamp!.Value.CompareTo(new MediaTimestamp(index, new(1, 6))));
                    MediaDuration duration = frame.Duration!.Value;
                    Assert.Equal(0, new MediaTimestamp(duration.Value, duration.TimeBase).CompareTo(new MediaTimestamp(1, new(1, 6))));
                    for (int plane = 0; plane < frame.Planes.Count; plane++)
                    {
                        for (int row = 0; row < frame.Planes[plane].Height; row++)
                        {
                            hash.AppendData(frame.GetRow(plane, row));
                        }
                    }
                    Assert.Equal(expected[index], Convert.ToHexStringLower(hash.GetHashAndReset()));
                }
                Assert.Null(await session.ReadFrameAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
