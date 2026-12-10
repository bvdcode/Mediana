// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Mediana.Codecs.Aac;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcContainerTests
    {
        [Theory]
        [InlineData("rext-422p10.mp4", "yuv422p10", VideoChromaSampling.Sampling422, "0d14013c180e5ad60552638d91de2851462e106aefa0ad04ab50f4fed6531d17")]
        [InlineData("rext-gbrp8.mp4", "gbrp8", VideoChromaSampling.Sampling444, "50b5d0b812a3f52d302edf634f2ba36b05a7c58ac49f0784b3afdbb72c3993dd")]
        [InlineData("rext-444p12.mp4", "yuv444p12", VideoChromaSampling.Sampling444, "2e5850558406d2ad478dd2d5fae32ad8eff09367cf4a49b4916bba1bffdabd78")]
        [InlineData("rext-gray10.mp4", "gray10", VideoChromaSampling.Monochrome, "cacdb28d1daa0c4d94664c5a8a495ac75ea5f4b44ee3025f690b97c2b49126bf")]
        public async Task RangeExtensionTracksPreserveNativeSamples(string fixture, string pixelFormat, VideoChromaSampling chromaSampling, string expectedHash)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", fixture);
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory())
                .AddStreamMetadataReader(new HevcStreamMetadataReader())
                .AddVideoDecoder(new HevcDecoderFactory())
                .Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            MediaInfo probe = await engine.ProbeAsync(source);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(probe.StreamMetadata[0]);
            VideoStreamConfiguration configuration = Assert.Single(metadata.Configurations);
            Assert.Equal(pixelFormat, configuration.PixelFormat?.Name);
            Assert.Equal(chromaSampling, configuration.ChromaSampling);
            if (chromaSampling == VideoChromaSampling.Monochrome)
            {
                Assert.Null(configuration.ChromaBitDepth);
                Assert.Equal(ChromaLocation.Unspecified, configuration.Color.ChromaLocation);
            }

            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int count = 0;
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), streamIndex: 0))
            {
                while (await session.ReadFrameAsync() is VideoFrame frame)
                {
                    using (frame)
                    {
                        Assert.Equal(configuration.PixelFormat, frame.Format.PixelFormat);
                        AppendRows(hash, frame);
                    }
                    count++;
                }
            }
            Assert.Equal(24, count);
            Assert.Equal(expectedHash, Convert.ToHexStringLower(hash.GetHashAndReset()));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task QuickTimeMetadataTracksPreserveHevcSeekAndAacDecoding()
        {
            string file = Path.Combine(AppContext.BaseDirectory, "Data", "hevc-aac-mebx.mov");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(file));
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            Mp4ReadOptions options = new() { TimestampMode = Mp4TimestampMode.LinearMovie };
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator, options))
            {
                Assert.Equal(["mebx", "hevc", "mebx", "aac", "mebx"], reader.Streams.Select(stream => stream.CodecId));
                int value = 0;
                foreach (EncodedStreamInfo stream in reader.Streams.Where(stream => stream.Kind == MediaKind.Data))
                {
                    Assert.Equal(StreamFormats.QuickTimeBoxedMetadata, stream.Format);
                    Assert.Equal(1, reader.GetPacketCount(stream.StreamIndex));
                    using MediaPacket packet = await reader.ReadPacketAtAsync(stream.StreamIndex, 0);
                    Assert.Equal(new byte[] { 0, 0, 0, 9, 0, 0, 0, 1, (byte)++value }, packet.Data.ToArray());
                }
                Assert.Equal(3, value);
            }
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory(options))
                .AddVideoDecoder(new HevcDecoderFactory()).AddAudioDecoder(new AacDecoderFactory()).Build();
            MediaTimestamp time = new(1, new TimeBase(1, 2));
            await using (VisualSession session = await engine.OpenVisualAsync(source, allocator, new() { Request = new() { Time = time } }))
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Equal(64, frame.Format.Width);
                Assert.Equal(64, frame.Format.Height);
                Assert.Equal(VideoPixelFormat.Yuv420P10, frame.Format.PixelFormat);
                Assert.Equal(new MediaTimestamp(8573, new TimeBase(1, 16384)), frame.Timestamp);
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                AppendRows(hash, frame);
                Assert.Equal("f2f879b99dfd2ffb9055e53b7db289e7deb53d3280b4c30f787fbcef1793264f", Convert.ToHexStringLower(hash.GetHashAndReset()));
            }
            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), streamIndex: null))
            {
                int samples = 0;
                while (await session.ReadFrameAsync() is AudioFrame audio)
                {
                    using (audio)
                    {
                        Assert.Equal(44100, audio.Format.SampleRate);
                        Assert.Equal(2, audio.Format.Channels.Count);
                        samples += audio.SamplesPerChannel;
                    }
                }
                Assert.Equal(46080, samples);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("main8.mp4", 8, null)]
        [InlineData("main10.mp4", 10, null)]
        [InlineData("main8.mkv", 8, 83_333_333)]
        [InlineData("main10.mkv", 10, 83_333_333)]
        public async Task MainAndMain10KeepIndependentPacketBytesPresentationOrderAndProfiles(string name, int depth, int? frameDurationNanoseconds)
        {
            string root = Path.Combine(AppContext.BaseDirectory, "Data");
            using JsonDocument reference = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, name + ".json")));
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using FileStream file = File.OpenRead(Path.Combine(root, name));
            await using RandomAccessStreamByteSource source = new(file, leaveOpen: true);
            bool mp4 = Path.GetExtension(name) == ".mp4";
            await using (IIndexedContainerReader reader = mp4
                ? await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie })
                : await MatroskaReader.OpenAsync(source, allocator))
            {
                EncodedStreamInfo stream = Assert.Single(reader.Streams);
                Assert.Equal(HevcDecoderConfiguration.CodecId, stream.CodecId);
                Assert.Equal(StreamFormats.Hevc, stream.Format);
                HevcDecoderConfiguration config = HevcDecoderConfiguration.Read(stream.Configuration);
                Assert.Equal(depth, config.LumaBitDepth);
                Assert.Equal(depth, config.ChromaBitDepth);
                Assert.Equal(depth == 10 ? 2 : 1, config.Profile);
                Assert.Equal(1, config.ChromaFormat);
                Assert.Equal(4, config.LengthSize);
                Assert.Contains(config.Arrays, array => array.Type == 32);
                Assert.Contains(config.Arrays, array => array.Type == 33);
                Assert.Contains(config.Arrays, array => array.Type == 34);
                JsonElement expectedStream = reference.RootElement.GetProperty("streams")[0];
                string[] clock = expectedStream.GetProperty("time_base").GetString()!.Split('/');
                TimeBase timeBase = new(int.Parse(clock[0], CultureInfo.InvariantCulture), int.Parse(clock[1], CultureInfo.InvariantCulture));
                JsonElement packets = reference.RootElement.GetProperty("packets");
                Assert.Equal(packets.GetArrayLength(), reader.GetPacketCount(0));
                long[] presentationOrder = frameDurationNanoseconds.HasValue
                    ? packets.EnumerateArray().Select(packet => packet.GetProperty("pts").GetInt64()).Order().ToArray()
                    : [];
                TimeBase nanoseconds = new(1, 1_000_000_000);
                for (int index = packets.GetArrayLength() - 1; index >= 0; index--)
                {
                    JsonElement expected = packets[index];
                    using MediaPacket packet = await reader.ReadPacketAtAsync(0, index);
                    MediaTimestamp containerTime = new(expected.GetProperty("pts").GetInt64(), timeBase);
                    MediaTimestamp presentationTime = containerTime;
                    if (frameDurationNanoseconds is int duration)
                    {
                        int rank = Array.BinarySearch(presentationOrder, containerTime.Value);
                        Assert.InRange(rank, 0, presentationOrder.Length - 1);
                        MediaTimestamp origin = new MediaTimestamp(presentationOrder[0], timeBase).Rescale(nanoseconds, TimestampRounding.NearestEven);
                        presentationTime = new(origin.Value + (long)rank * duration, nanoseconds);
                        Assert.Equal(containerTime, presentationTime.Rescale(timeBase, TimestampRounding.NearestEven));
                    }
                    Assert.Equal(presentationTime, packet.PresentationTime);
                    if (mp4)
                    {
                        Assert.Equal(new MediaTimestamp(expected.GetProperty("dts").GetInt64(), timeBase), packet.DecodeTime);
                    }
                    else
                    {
                        Assert.Null(packet.DecodeTime);
                    }
                    Assert.Equal("SHA256:" + Convert.ToHexStringLower(SHA256.HashData(packet.Data.Span)), expected.GetProperty("data_hash").GetString());
                    Assert.Equal(expected.GetProperty("flags").GetString()!.Contains('K'), packet.IsKeyFrame);
                }
                ContainerSeekPoint seek = reader.FindSeekPoint(0, new MediaTimestamp(750, new(1, 1000)), reader.GetPacketCount(0))!.Value;
                Assert.Equal(0, seek.PacketIndex);
                Assert.Equal(0, file.Position);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.True(file.CanRead);
        }

        private static void AppendRows(IncrementalHash hash, VideoFrame frame)
        {
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    hash.AppendData(frame.GetRow(plane, row));
                }
            }
        }
    }
}
