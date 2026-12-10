// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Codecs.Vp9.Tests
{
    public class Vp9AlphaTests
    {
        private static string Input => Path.Combine(AppContext.BaseDirectory, "Data", "alpha.webm");

        [Fact]
        public async Task WebmProbeDecodeAndSeekPreserveFourNativePlanes()
        {
            string[] expected = (await File.ReadAllLinesAsync(Path.ChangeExtension(Input, ".sha256")))
                .Where(line => !line.StartsWith('#')).Select(line => line.Split(',')[^1].Trim().ToUpperInvariant()).ToArray();
            Vp9DecoderFactory decoder = new();
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddVideoDecoder(decoder).AddStreamMetadataReader(new Vp9StreamMetadataReader()).Build();
            MediaBufferAllocator allocator = new(8 << 20);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Input));
            MediaInfo info = await engine.ProbeAsync(source);
            Assert.Equal(StreamFormats.Vp9WithAlpha, Assert.Single(info.Streams).Format);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(info.StreamMetadata[0]);
            Assert.Same(VideoPixelFormat.Yuva420P8, Assert.Single(metadata.Configurations).PixelFormat);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            List<MediaTimestamp> timestamps = [];
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), null))
            {
                while (await session.ReadFrameAsync() is VideoFrame frame)
                {
                    using (frame)
                    {
                        Assert.Same(VideoPixelFormat.Yuva420P8, frame.Format.PixelFormat);
                        Assert.Equal(expected[timestamps.Count], Hash(frame, hash));
                        timestamps.Add(Assert.IsType<MediaTimestamp>(frame.Timestamp));
                    }
                }
                Assert.Equal(expected.Length, timestamps.Count);
                foreach (int index in new[] { 8, 0, 4, 8 })
                {
                    MediaTimestamp target = timestamps[index];
                    await session.SeekAsync(target);
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAtOrAfterAsync(target));
                    Assert.Equal(target, frame.Timestamp);
                    Assert.Equal(expected[index], Hash(frame, hash));
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ShowExistingColorUsesTheCurrentAlphaAndSeekRequiresBothKeyFrames()
        {
            MediaBufferAllocator packetAllocator = new(4 << 20);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Input));
            await using MatroskaReader reader = await MatroskaReader.OpenAsync(source, packetAllocator);
            using MediaPacket key = await reader.ReadPacketAtAsync(0, 0);
            using MediaPacket inter = await reader.ReadPacketAtAsync(0, 1);
            int alphaIndex = Enumerable.Range(0, inter.SideDataCount)
                .Single(index => inter.GetSideData(index).Kind == EncodedAlphaPlane.Kind);
            using MediaPacketSideData nextAlpha = inter.RetainSideData(alphaIndex);
            using MediaBuffer openingColor = key.RetainData();
            using MediaPacket differentKey = new(0, openingColor, sideData: [nextAlpha]);
            using MediaPacket missingAlpha = new(0, openingColor);
            Vp9DecoderFactory factory = new();
            EncodedStreamInfo stream = Assert.Single(reader.Streams);
            IRandomAccessInspector inspector = factory.CreateRandomAccessInspector(stream);
            Assert.True(inspector.IsRandomAccess(key));
            Assert.False(inspector.IsRandomAccess(differentKey));
            Assert.False(inspector.IsRandomAccess(missingAlpha));

            MediaBufferAllocator allocator = new(4 << 20);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(stream, allocator);
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(missingAlpha));
            Assert.Equal(0, allocator.AllocatedBytes);
            decoder.Reset();
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(key));
            using VideoFrame first = decoder.Receive().Value;
            using WritableMediaBuffer showExisting = packetAllocator.Allocate(1);
            showExisting.Span[0] = 0x88;
            using MediaBuffer encoded = showExisting.Publish();
            using MediaPacket repeatedColor = new(0, encoded, sideData: [nextAlpha]);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(repeatedColor));
            using VideoFrame repeated = decoder.Receive().Value;
            decoder.Reset();
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(key));
            decoder.Receive().Value.Dispose();
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(inter));
            using VideoFrame second = decoder.Receive().Value;
            Assert.False(first.GetRow(3, 0).SequenceEqual(second.GetRow(3, 0)));
            for (int plane = 0; plane < 3; plane++)
            {
                AssertPlaneEqual(first, repeated, plane);
            }
            AssertPlaneEqual(second, repeated, 3);
        }

        private static string Hash(VideoFrame frame, IncrementalHash hash)
        {
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    hash.AppendData(frame.GetRow(plane, row));
                }
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }

        private static void AssertPlaneEqual(VideoFrame expected, VideoFrame actual, int plane)
        {
            for (int row = 0; row < expected.Planes[plane].Height; row++)
            {
                Assert.True(expected.GetRow(plane, row).SequenceEqual(actual.GetRow(plane, row)));
            }
        }
    }
}
