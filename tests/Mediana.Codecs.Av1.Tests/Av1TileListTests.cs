// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Tests;

namespace Mediana.Codecs.Av1.Tests
{
    public class Av1TileListTests
    {
        [Fact]
        public void RepeatedCameraCoordinatesReconstructEachTileIndependently()
        {
            byte[] data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "largeScaleTileLists.obu"));
            List<ReadOnlyMemory<byte>> units = Av1PictureSequenceTestInput.Packets(data);
            Assert.Equal(7, units.Count);
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (Av1TileListDecoder decoder = new(allocator))
            {
                Assert.Throws<InvalidOperationException>(() => decoder.PrepareCamera(units[4].Span));
                for (int index = 0; index < 4; index++)
                {
                    decoder.AddAnchor(units[index].Span);
                }
                decoder.PrepareCamera(units[4].Span);
                Assert.Throws<InvalidDataException>(() => decoder.Decode(units[5].Span[..^1]));

                MediaDuration duration = new(1, new(1, 24));
                for (int index = 5; index < units.Count; index++)
                {
                    MediaTimestamp timestamp = new(index - 5, duration.TimeBase);
                    using Av1TileListFrame picture = decoder.Decode(units[index].Span, timestamp, duration);
                    Assert.Equal(timestamp, picture.Frame.Timestamp);
                    Assert.Equal(duration, picture.Frame.Duration);
                    Assert.Equal(512, picture.Frame.Format.Width);
                    Assert.Equal(512, picture.Frame.Format.Height);
                    Assert.Equal(64, picture.TileWidth);
                    Assert.Equal(64, picture.TileHeight);
                    Assert.Equal(4, picture.TileCount);
                    AppendTileSamples(picture, hash);
                }
            }
            Assert.Equal("9f662158d34935cc1e3616883896945defc19541656d96b8253e75ef41f74591",
                Convert.ToHexStringLower(hash.GetHashAndReset()));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void AppendTileSamples(Av1TileListFrame picture, IncrementalHash hash)
        {
            for (int tile = 0; tile < picture.TileCount; tile++)
            {
                for (int plane = 0; plane < picture.Frame.Planes.Count; plane++)
                {
                    int tileSide = plane == 0 ? picture.TileWidth : picture.TileWidth / 2;
                    int left = tile * tileSide;
                    for (int row = 0; row < tileSide; row++)
                    {
                        hash.AppendData(picture.Frame.GetRow(plane, row).Slice(left, tileSide));
                    }
                }
            }
        }
    }
}
