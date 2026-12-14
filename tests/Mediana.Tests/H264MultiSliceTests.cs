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

        [Theory]
        [InlineData(false, 8 * 1024 * 1024L)]
        [InlineData(true, 8 * 1024 * 1024L)]
        [InlineData(true, long.MaxValue)]
        public async Task ProgressiveRowSlicesPreserveFilteredPixelsAndPresentationClocks(bool cabac, long budget)
        {
            string[] expected = cabac ?
            [
                "401b3e622685c20ca352bd2411c13850456e661e217bf4dea36d9da72447a4a9",
                "33278546b85bffcbc123c141417d02967592a86b779536a5a974cf3e1a6fce48",
                "cd6bec1790a35b1dfffca1e7702d4de2ca1f7c2434f624b98516aa8d7146e081",
                "b3db645ee9a46bd217a9a44e8ad78bbd29e479c29924aaae307c086bb34eeca3",
                "89eeca0ba3436034b60c6a8bf972adfbdf8cdc0416c40a8cba3b57ed64f24014",
                "8dec10fcaf3307a90b90a1145db52cb8c837e9447d0d0cfda6c4c63db1f0b31b"
            ] :
            [
                "6f472857213fc6192d8565aaf89b3e6ee613e8076aff57c8fc0dd87bbd2eaf79",
                "ca4ac6582c7ca0a168b7610ff0732909a0b2ec5904f3b88272cf9441e8849800",
                "b9e65da00ff8edb2c83d55e9560db096f3a92cb661b063d2b3eae4b4e8141706",
                "e9a584bf36823f1e48d14630c4bc02913b1ce00ea875178df731f053e04b771f",
                "83036b011a051bab2ebcfa62a2f289bd59bc9e9aa16214c281e1916c2bcf4d7b",
                "c47c5e9e4b019cd7e1cb952034d13dffde743cff82e964a0c431a5824c2384fc"
            ];
            string name = cabac ? "avc-progressive-row-slices-cabac.mp4" : "avc-progressive-row-slices.mp4";
            await VerifyRowSlicesAsync(name, budget, expected);
        }

        [Theory]
        [InlineData(true, long.MaxValue)]
        [InlineData(true, 8 * 1024 * 1024L)]
        [InlineData(false, long.MaxValue)]
        public async Task BidirectionalRowSlicesPreserveReferencesAndCrossSliceFiltering(bool adaptive, long budget)
        {
            string[] expected = adaptive ?
            [
                "12d415fa3ee9f89949089ee3b2f148c1d5115593b28ffc11ab139478b89eef18",
                "494ca17a13e5519efa7e3dfc57661a89cee34918056108f0c7333c304ee6d8a5",
                "4ad582e600501ca07908d72d7c30991a43415624e3418d805c61305e6623d79d",
                "c68dadc2687d9f43c02ec4e760b01699fe16ab2bc8ee32e093d44918cc27a62f",
                "eb9ee008a6ead580379db9c3bcd9378c7ce7176abc0c38b3bd1026b141520a47",
                "fa2729444bbc2cf9343d06ad7388d91da521edb763685d61cbbdfc0be72c6577"
            ] :
            [
                "06c353b718a984837fef2f02057c63e4543b08105427ab25c9d5510c755adb02",
                "30b6545dcd55682a5dd332a60a384e0ef79aa769b031ee2104f9f050975e8a3f",
                "eaa56e62f395324e918f62cb3d4dd47775626bb23ee2ef319ae0c44d7146c06b",
                "e2457e7325238f204cd17132cb672f774b07ce85193018385ed75f4cfb1bda40",
                "423d81ec3ed823732be250758c2966bf073c20ac12ca12b0d51aae69e56c206a",
                "e62d6993b91d01ee90d95085a837bea6e27db53df11cd2ff088c0406dd38f7dd"
            ];
            string name = adaptive ? "avc-adaptive-row-slices-b.mp4" : "avc-progressive-row-slices-b.mp4";
            await VerifyRowSlicesAsync(name, budget, expected);
        }

        private static async Task VerifyRowSlicesAsync(string name, long budget, string[] expected)
        {
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                .AddVideoDecoder(new H264DecoderFactory()).Build();
            MediaBufferAllocator allocator = new(budget);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Mp4TestData.PathFor(name)));
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator.CreateScope(long.MaxValue), new(), 0))
            {
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                for (int index = 0; index < expected.Length; index++)
                {
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                    Assert.Equal(0, frame.Timestamp!.Value.CompareTo(new MediaTimestamp(index, new(1, 6))));
                    MediaDuration duration = frame.Duration!.Value;
                    Assert.Equal(0, new MediaTimestamp(duration.Value, duration.TimeBase).CompareTo(new MediaTimestamp(1, new(1, 6))));
                    Assert.Equal(expected[index], HashFrame(frame, hash));
                }
                Assert.Null(await session.ReadFrameAsync());
                MediaTimestamp target = new(4, new TimeBase(1, 6));
                await session.SeekAsync(target);
                using VideoFrame selected = Assert.IsType<VideoFrame>(await session.ReadFrameAtOrAfterAsync(target));
                Assert.Equal(0, selected.Timestamp!.Value.CompareTo(target));
                Assert.Equal(expected[4], HashFrame(selected, hash));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static string HashFrame(VideoFrame frame, IncrementalHash hash)
        {
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    hash.AppendData(frame.GetRow(plane, row));
                }
            }
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
    }
}
