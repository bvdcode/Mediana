// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Opus;
using Mediana.Codecs.Vorbis;
using Mediana.Codecs.Vp8;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.IO;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaSequentialReaderTests
    {
        [Theory]
        [InlineData("Matroska", "aac-lace-ebml.mka")]
        [InlineData("Matroska", "aac-lace-fixed.mka")]
        [InlineData("Matroska", "aac-lace-xiph.mka")]
        [InlineData("Matroska", "aac-lace-group-ebml.mka")]
        [InlineData("Matroska", "avc-aac-attachment.mkv")]
        [InlineData("Matroska", "mpeg2-pcm.mkv")]
        [InlineData("Matroska", "movie-two-audio.mkv")]
        [InlineData("Matroska", "flac-offset.mka")]
        [InlineData("Matroska", "mp3-low-rate.mka")]
        [InlineData("Matroska", "mp3-padding.mka")]
        [InlineData("Matroska", "opus-mono.webm")]
        [InlineData("Matroska", "vorbis-mono.webm")]
        [InlineData("Vp8", "motion.webm")]
        [InlineData("Vp8", "altref.webm")]
        [InlineData("Vp9", "alpha.webm")]
        [InlineData("Vp9", "altref.webm")]
        [InlineData("Av1", "interOrdered.mkv")]
        public async Task ForwardPacketsMatchIndexedContentAndAudioClocks(string folder, string file)
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", folder, file));
            await using RandomAccessStreamByteSource reference = new(new MemoryStream(bytes));
            await using EbmlElementTestSource input = new(bytes) { Length = null, MaximumRead = 17 };
            await using (MatroskaReader indexed = await MatroskaReader.OpenAsync(reference, allocator))
            await using (IContainerReader reader = await new MatroskaReaderFactory().OpenAsync(input, allocator))
            {
                Assert.IsType<MatroskaSequentialReader>(reader);
                Assert.Equal(indexed.Info.FormatId, reader.Info.FormatId);
                Assert.Equal(indexed.Info.DeclaredDuration, reader.Info.DeclaredDuration);
                Assert.Equal(indexed.Streams.Count, reader.Streams.Count);
                for (int i = 0; i < indexed.Streams.Count; i++)
                {
                    Assert.True(indexed.Streams[i].Configuration.Span.SequenceEqual(reader.Streams[i].Configuration.Span));
                }
                Assert.All(reader.Info.StreamInfo!.Values, stream => Assert.Null(stream.PacketIndex));
                while (await indexed.ReadPacketAsync() is MediaPacket expected)
                {
                    using (expected)
                    {
                        using MediaPacket actual = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                        Assert.Equal(expected.StreamIndex, actual.StreamIndex);
                        Assert.Equal(expected.IsKeyFrame, actual.IsKeyFrame);
                        Assert.True(expected.Data.Span.SequenceEqual(actual.Data.Span));
                        Assert.Equal(expected.SideDataCount, actual.SideDataCount);
                        for (int i = 0; i < expected.SideDataCount; i++)
                        {
                            Assert.Equal(expected.GetSideData(i).Kind, actual.GetSideData(i).Kind);
                            Assert.True(expected.GetSideData(i).Data.Span.SequenceEqual(actual.GetSideData(i).Data.Span));
                        }
                        if (reader.Streams[actual.StreamIndex].Kind == MediaKind.Audio)
                        {
                            Assert.Equal(expected.PresentationTime, actual.PresentationTime);
                            Assert.Equal(expected.Duration, actual.Duration);
                        }
                    }
                }
                Assert.Null(await reader.ReadPacketAsync());
                Assert.Null(await reader.ReadPacketAsync());
                Assert.Equal(bytes.Length, input.BytesRead);
            }
            Assert.False(input.IsDisposed);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task BufferedMetadataValidatesCrcAndOwnsConfigurationsForSparseTrackNumbers()
        {
            byte[] checksum = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(checksum, IeeeCrc32.Compute(InfoFields));
            byte[] CreateDocument() => Document(Field(0x1549A966, [.. Field(0xBF, checksum), .. InfoFields]),
                Field(0x1654AE6B, [.. NativeTrack(7), .. NativeTrack(2), .. NativeTrack(1)]),
                Cluster(Unsigned(0xE7, 0), Block(track: 2), Block(track: 7), Block(track: 1)));

            MediaBufferAllocator allocator = new(12288);
            await using EbmlElementTestSource source = new(CreateDocument()) { Length = null, MaximumRead = 3 };
            IReadOnlyList<EncodedStreamInfo> streams;
            await using (MatroskaSequentialReader reader = await MatroskaSequentialReader.OpenAsync(source, allocator))
            {
                streams = reader.Streams;
                foreach (int index in new[] { 1, 0, 2 })
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                    Assert.Equal(index, packet.StreamIndex);
                }
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            using (WritableMediaBuffer recycled = allocator.Allocate(4096))
            {
                recycled.Memory.Span.Fill(0xFF);
                Assert.All(streams, stream => Assert.Equal(new byte[] { 10, 20 }, stream.Configuration.ToArray()));
            }

            checksum[0] ^= 1;
            await using EbmlElementTestSource corrupt = new(CreateDocument()) { Length = null };
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
                await MatroskaSequentialReader.OpenAsync(corrupt, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task UnknownExtentsDoNotDelayPacketsOrInvalidateOldLeases()
        {
            byte[] prefix = [.. Field(0x1A45DFA3, Field(0x4282, "matroska"u8)), 0x18, 0x53, 0x80, 0x67, 0xFF,
                .. Field(0x1549A966, InfoFields), .. Tracks, 0x1F, 0x43, 0xB6, 0x75, 0xFF, .. Unsigned(0xE7, 0),
                .. Block(track: 5, payload: [1, 2, 3])];
            byte[] bytes = [.. prefix, .. Cluster(Unsigned(0xE7, 10), Block(track: 5, payload: [4]))];
            TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using EbmlElementTestSource input = new(bytes)
            {
                Length = null,
                MaximumRead = 1,
                ReadGateOffset = prefix.Length,
                ReadGate = gate.Task
            };
            MediaBufferAllocator allocator = new(32768);
            MediaPacket retained;
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
            await using (MatroskaSequentialReader reader = await MatroskaSequentialReader.OpenAsync(input, allocator,
                cancellationToken: timeout.Token))
            {
                retained = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(prefix.Length, input.BytesRead);
                gate.SetResult();
                using MediaPacket second = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(10_000_000, second.PresentationTime!.Value.Value);
                Assert.Equal(4, second.Data.Span[0]);
                Assert.Null(await reader.ReadPacketAsync(timeout.Token));
            }
            using (retained)
            {
                Assert.True(retained.Data.Span.SequenceEqual(new byte[] { 1, 2, 3 }));
                Assert.True(allocator.AllocatedBytes > 0);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task SequentialSelectionPreservesRandomCursorAndSkipsFullIndex()
        {
            byte[] bytes = Document(Field(0x1549A966, InfoFields), Tracks,
                Cluster(Unsigned(0xE7, 0), Block(track: 5), Block(track: 5, payload: new byte[65536])));
            using MemoryStream stream = new(bytes);
            await using RandomAccessStreamByteSource source = new(stream, true);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory(new() { Sequential = true, MaxIndexBytes = 1 })).Build();
            await using ContainerSession session = await engine.OpenContainerAsync(source);
            Assert.False(session.CanReadPacketsAt);
            using MediaPacket first = Assert.IsType<MediaPacket>(await session.ReadPacketAsync());
            Assert.Equal(0, stream.Position);
            Assert.Equal(0xAB, first.Data.Span[0]);
        }

        [Fact]
        public async Task LargePacketSpanningMultipleWindowsSurvivesReaderDisposal()
        {
            byte[] payload = new byte[135_007];
            new Random(13).NextBytes(payload);
            byte[] bytes = Document(Field(0x1549A966, InfoFields), Tracks,
                Cluster(Unsigned(0xE7, 0), Block(track: 5, payload: payload), Block(track: 5, timestamp: 1)));
            MediaBufferAllocator allocator = new(524288);
            await using EbmlElementTestSource input = new(bytes) { Length = null, MaximumRead = 121 };
            MediaPacket retained;
            await using (MatroskaSequentialReader reader = await MatroskaSequentialReader.OpenAsync(input, allocator))
            {
                retained = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                using MediaPacket second = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(0xAB, second.Data.Span[0]);
                Assert.Null(await reader.ReadPacketAsync());
            }
            using (retained)
            {
                Assert.True(payload.AsSpan().SequenceEqual(retained.Data.Span));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ReservedFlagsAndMissingClusterClockAreRejectedBeforeReturningData()
        {
            byte[][] clusters = [Cluster(Unsigned(0xE7, 0), Block(track: 5, flags: 0x40)), Cluster(Block(track: 5))];
            MediaBufferAllocator allocator = new(32768);
            foreach (byte[] cluster in clusters)
            {
                byte[] bytes = Document(Field(0x1549A966, InfoFields), Tracks, cluster);
                await using StreamByteSource input = new(new MemoryStream(bytes));
                await using MatroskaSequentialReader reader = await MatroskaSequentialReader.OpenAsync(input, allocator);
                await Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task TruncatedFrameFailsAndDoesNotTurnIntoEndOfStream()
        {
            byte[] bytes = Document(Field(0x1549A966, InfoFields), Tracks,
                Cluster(Unsigned(0xE7, 0), Block(track: 5, payload: new byte[16384])));
            await using EbmlElementTestSource source = new(bytes.AsMemory(0, bytes.Length - 1)) { Length = null };
            MediaBufferAllocator allocator = new(131072);
            await using (MatroskaSequentialReader reader = await MatroskaSequentialReader.OpenAsync(source, allocator))
            {
                await Assert.ThrowsAsync<EndOfStreamException>(async () => await reader.ReadPacketAsync());
                await Assert.ThrowsAsync<InvalidOperationException>(async () => await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task PublicReadLimitsAndCancellationApplyBeforeTheNextBlock()
        {
            byte[] bytes = Document(Field(0x1549A966, InfoFields), Tracks,
                Cluster(Unsigned(0xE7, 0), Block(track: 5), Block(track: 5, payload: new byte[65536])));
            MediaBufferAllocator allocator = new(32768);
            MatroskaReadOptions[] limits = [new() { MaxBlocks = 1 }, new() { MaxFrameBytes = 1 }, new() { MaxPacketsPerTrack = 1 }];
            foreach (MatroskaReadOptions options in limits)
            {
                await using EbmlElementTestSource source = new(bytes) { Length = null };
                await using MatroskaSequentialReader reader = await MatroskaSequentialReader.OpenAsync(source, allocator, options);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await reader.ReadPacketAsync(new(true)));
                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                await Assert.ThrowsAsync<NotSupportedException>(async () => await reader.ReadPacketAsync());
                Assert.True(source.BytesRead < bytes.Length);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("opus-mono.webm", 48816)]
        [InlineData("vorbis-mono.webm", 45632)]
        public async Task EngineDecodesAudioFromSequentialProbeReplay(string filename, int expected)
        {
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddAudioDecoder(new OpusDecoderFactory()).AddAudioDecoder(new VorbisDecoderFactory()).Build();
            await using StreamByteSource source = new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", filename)));
            await using AudioSession session = await engine.OpenAudioAsync(source, 0);
            int count = 0;
            while (await session.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    count += frame.SamplesPerChannel;
                }
            }
            Assert.Equal(expected, count);
        }

        [Fact]
        public async Task EngineDecodesVideoAfterSequentialProbeReplay()
        {
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory()).AddVideoDecoder(new Vp8DecoderFactory()).Build();
            await using StreamByteSource source = new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "Vp8", "motion.webm")));
            await using VideoSession session = await engine.OpenVideoAsync(source, 0);
            using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            Assert.True(frame.Data.Length > 0);
        }
    }
}
