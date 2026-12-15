// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Codecs.Vp8;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;

namespace Mediana.Tests
{
    public class Vp8AlphaTests
    {
        [Fact]
        public async Task MatroskaAlphaIsDecodedThroughTheNormalVideoSessionAndPreservedOnSeek()
        {
            byte[][] frames = await ReadCodedPicturesAsync();
            byte[] document = Document(AlphaBlock(frames[0], 0, 0x80), AlphaBlock(frames[1], 40, 0, dependent: true));
            List<string> warnings = [];
            MediaBufferAllocator allocator = new(4 << 20);
            await using TrackingRandomAccessSource source = new(document);
            MatroskaReadOptions options = new() { WarningHandler = warnings.Add };
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator, options))
            {
                Assert.Equal(StreamFormats.Vp8WithAlpha, Assert.Single(reader.Streams).Format);
                using MediaPacket first = await reader.ReadPacketAtAsync(0, 0);
                Assert.True(first.IsKeyFrame);
                Assert.True(first.TryGetSideData(EncodedAlphaPlane.Kind, out MediaPacketSideDataView alpha));
                Assert.True(first.TryGetSideData(MatroskaBlockAdditional.GetKind(1), out MediaPacketSideDataView native));
                Assert.True(alpha.Data.Equals(native.Data));
                Assert.Equal(frames[0], alpha.Data.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Contains("1 Matroska BlockGroup", Assert.Single(warnings), StringComparison.Ordinal);
            await Assert.ThrowsAsync<InvalidDataException>(() => MatroskaReader.OpenAsync(source, allocator,
                new() { ValidationMode = MediaValidationMode.Strict }).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);

            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory(options))
                .AddVideoDecoder(new Vp8DecoderFactory()).Build();
            await using VideoSession session = await engine.OpenVideoAsync(source);
            using VideoFrame firstFrame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            using VideoFrame nextFrame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            AssertAlphaMatchesLuma(firstFrame);
            AssertAlphaMatchesLuma(nextFrame);
            MediaTimestamp target = nextFrame.Timestamp!.Value;
            await session.SeekAsync(target);
            using VideoFrame repeated = Assert.IsType<VideoFrame>(await session.ReadFrameAtOrAfterAsync(target));
            Assert.Equal(nextFrame.Timestamp, repeated.Timestamp);
            Assert.Equal(nextFrame.Data.ToArray(), repeated.Data.ToArray());
        }

        [Fact]
        public async Task RemuxedWebmDeclaresAlphaAndSurvivesStrictReopening()
        {
            byte[][] frames = await ReadCodedPicturesAsync();
            byte[] data = Document(false, AlphaBlock(frames[0], 0, 0), AlphaBlock(frames[1], 40, 0, dependent: true));
            MediaBufferAllocator allocator = new(4 << 20);
            await using TrackingRandomAccessSource source = new(data);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddContainerWriter(new WebmWriterFactory()).Build();
            using MemoryStream output = new();
            await engine.RemuxAsync(source, output, "webm", allocator);
            Assert.Equal(0, allocator.AllocatedBytes);

            await using TrackingRandomAccessSource copy = new(output.ToArray());
            MatroskaReadOptions strict = new() { ValidationMode = MediaValidationMode.Strict };
            await using MatroskaReader reader = await MatroskaReader.OpenAsync(copy, allocator, strict);
            Assert.Equal(1ul, Assert.Single(reader.Tracks).MaximumBlockAdditionId);
            Assert.Equal(StreamFormats.Vp8WithAlpha, reader.Streams[0].Format);
            for (int i = 0; i < frames.Length; i++)
            {
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, i);
                Assert.Equal(i == 0, packet.IsKeyFrame);
                Assert.True(packet.TryGetSideData(EncodedAlphaPlane.Kind, out MediaPacketSideDataView alpha));
                Assert.True(alpha.Data.Span.SequenceEqual(frames[i]));
            }
        }

        [Fact]
        public async Task CompatibleModeUsesTheDeclaredAlphaMappingWhenTheIdLimitIsUnspecified()
        {
            byte[][] frames = await ReadCodedPicturesAsync();
            byte[] data = Document(false, AlphaBlock(frames[0], 0, 0), AlphaBlock(frames[1], 40, 0, dependent: true));
            MediaBufferAllocator allocator = new(1 << 20);
            List<string> warnings = [];
            await using TrackingRandomAccessSource source = new(data);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator, new() { WarningHandler = warnings.Add }))
            {
                Assert.Equal(0ul, Assert.Single(reader.Tracks).MaximumBlockAdditionId);
                for (int index = 0; index < frames.Length; index++)
                {
                    using MediaPacket packet = await reader.ReadPacketAtAsync(0, index);
                    Assert.True(packet.TryGetSideData(EncodedAlphaPlane.Kind, out MediaPacketSideDataView alpha));
                    Assert.Equal(frames[index], alpha.Data.ToArray());
                }
                Assert.Contains("MaxBlockAdditionID", Assert.Single(warnings), StringComparison.Ordinal);
            }
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator, new() { ValidationMode = MediaValidationMode.Strict }))
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPacketAtAsync(0, 0).AsTask());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task RestartRequiresIndependentAlphaAndFailedReadsReleaseBothLayers()
        {
            byte[][] frames = await ReadCodedPicturesAsync();
            Vp8DecoderFactory factory = new();
            EncodedStreamInfo stream = new(0, MediaKind.Video, "vp8", StreamFormats.Vp8WithAlpha, new(1, 25));
            IRandomAccessInspector inspector = factory.CreateRandomAccessInspector(stream);
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(Document(AlphaBlock(frames[0], 0, 0),
                AlphaBlock(frames[0], 40, 0, alpha: frames[1]), AlphaBlock(frames[0], 80, 0, alpha: [])));
            await using MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator);
            using MediaPacket key = await reader.ReadPacketAtAsync(0, 0);
            using MediaPacket interAlpha = await reader.ReadPacketAtAsync(0, 1);
            using MediaPacket missingAlpha = await reader.ReadPacketAtAsync(0, 2);
            Assert.True(inspector.IsRandomAccess(key));
            Assert.False(inspector.IsRandomAccess(interAlpha));
            Assert.False(inspector.IsRandomAccess(missingAlpha));
            MediaBufferAllocator decoderAllocator = new(1 << 20);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(stream, decoderAllocator);
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(interAlpha));
            Assert.Equal(0, decoderAllocator.AllocatedBytes);
            decoder.Reset();
            decoder.TrySend(key);
            using (VideoFrame picture = decoder.Receive().Value) { AssertAlphaMatchesLuma(picture); }
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(interAlpha));
            decoder.Receive().Value.Dispose();
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(missingAlpha));
            Assert.Equal(0, decoderAllocator.AllocatedBytes);
        }

        private static void AssertAlphaMatchesLuma(VideoFrame frame)
        {
            Assert.Same(VideoPixelFormat.Yuva420P8, frame.Format.PixelFormat);
            for (int row = 0; row < frame.Format.Height; row++)
            {
                Assert.True(frame.GetRow(0, row).SequenceEqual(frame.GetRow(3, row)));
            }
        }

        private static async Task<byte[][]> ReadCodedPicturesAsync()
        {
            byte[] file = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Vp8", "motion.ivf"));
            int firstLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(32)));
            int second = 44 + firstLength;
            int secondLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(second)));
            return [file.AsSpan(44, firstLength).ToArray(), file.AsSpan(second + 12, secondLength).ToArray()];
        }

        private static byte[] AlphaBlock(byte[] color, short time, byte flags, bool dependent = false, byte[]? alpha = null)
        {
            alpha ??= color;
            byte[] addition = alpha.Length == 0 ? [] : Field(0x75A1, Field(0xA6, Field(0xA5, alpha)));
            byte[] reference = dependent ? Signed(0xFB, -40) : [];
            return Field(0xA0, [.. Block(0xA1, timestamp: time, flags: flags, payload: color), .. reference, .. addition]);
        }

        private static byte[] Document(params byte[][] blocks) => Document(true, blocks);

        private static byte[] Document(bool declareLimit, params byte[][] blocks)
        {
            byte[] video = Field(0xE0, [.. Unsigned(0xB0, 64), .. Unsigned(0xBA, 48), .. Unsigned(0x53C0, 1)]);
            byte[] limit = declareLimit ? Unsigned(0x55EE, 1) : [];
            byte[] track = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 1), .. Unsigned(0x83, 1),
                .. Field(0x86, "V_VP8"u8), .. limit, .. video]);
            return MatroskaReaderTestData.Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, track),
                Cluster([Unsigned(0xE7, 0), .. blocks]));
        }
    }
}
