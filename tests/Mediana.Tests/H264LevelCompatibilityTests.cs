// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    public class H264LevelCompatibilityTests
    {
        [Fact]
        public async Task UnderstatedLevelPreservesEveryReorderedPictureAndTimestamp()
        {
            string root = Path.Combine(AppContext.BaseDirectory, "Data", "Mp4");
            string[] hashes = await File.ReadAllLinesAsync(Path.Combine(root, "avc-understated-level.sha256"));
            List<string> warnings = [];
            Mp4ReaderFactory reader = new(new() { TimestampMode = Mp4TimestampMode.LinearMovie });
            MediaEngine engine = new MediaEngineBuilder().AddContainer(reader)
                .AddVideoDecoder(new H264DecoderFactory(null, warnings.Add)).Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(root, "avc-understated-level.mp4")));
            MediaEngine inspector = new MediaEngineBuilder().AddContainer(reader)
                .AddStreamMetadataReader(new H264StreamMetadataReader(new() { WarningHandler = warnings.Add })).Build();
            MediaInfo info = await inspector.ProbeAsync(source);
            Assert.Single(info.StreamMetadata);
            Assert.Contains("level_idc 10", Assert.Single(warnings), StringComparison.Ordinal);
            warnings.Clear();
            await using VideoSession session = await engine.OpenVideoAsync(source);
            using IncrementalHash pixels = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int index = 0; index < hashes.Length; index++)
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Equal(0, frame.Timestamp!.Value.CompareTo(new MediaTimestamp(index, new TimeBase(1, 8))));
                for (int plane = 0; plane < frame.Planes.Count; plane++)
                {
                    for (int y = 0; y < frame.Planes[plane].Height; y++)
                    {
                        pixels.AppendData(frame.GetRow(plane, y));
                    }
                }
                Assert.Equal(hashes[index], Convert.ToHexStringLower(pixels.GetHashAndReset()));
            }
            Assert.Null(await session.ReadFrameAsync());
            Assert.Contains("level_idc 10", Assert.Single(warnings), StringComparison.Ordinal);
            MediaEngine strict = new MediaEngineBuilder().AddContainer(reader)
                .AddVideoDecoder(new H264DecoderFactory(new() { ValidationMode = MediaValidationMode.Strict })).Build();
            await Assert.ThrowsAsync<InvalidDataException>(async () => await strict.OpenVideoAsync(source));
        }
    }
}
