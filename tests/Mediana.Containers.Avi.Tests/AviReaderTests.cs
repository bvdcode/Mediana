// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.Pcm;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Processing;

namespace Mediana.Containers.Avi.Tests
{
    public class AviReaderTests
    {
        [Fact]
        public async Task PacketWithUnknownPictureOrderKeepsItsDecodeClockAndIndependentLease()
        {
            byte[] input = AviTestData.Build(AviIndexKind.Relative, fourCc: "TEST");
            MediaBufferAllocator allocator = new(1024 * 1024, MemoryPool<byte>.Shared);
            await using AviTestSource source = new(input, 2);
            MediaPacket retained;
            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Null(packet.PresentationTime);
                Assert.Equal(new MediaTimestamp(3, new(1001, 30000)), packet.DecodeTime);
                retained = packet.Retain();
            }
            using (retained)
            {
                Assert.Equal(new byte[] { 0xff, 0xd8, 1, 2, 0xff, 0xd9, 9 }, retained.Data.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task CancellationAfterPayloadReadReleasesTheWritableBufferAndAllowsRetry()
        {
            byte[] input = AviTestData.Build(AviIndexKind.Relative);
            using CancellationTokenSource cancellation = new();
            bool cancel = false;
            int payload = input.AsSpan().IndexOf("movi"u8) + 12;
            await using AviTestSource source = new(input, onOffset: offset =>
            {
                if (cancel && offset == payload)
                {
                    cancellation.Cancel();
                }
            });
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            long indexed = allocator.AllocatedBytes;
            cancel = true;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await reader.ReadPacketAtAsync(0, 0, cancellation.Token));
            Assert.Equal(indexed, allocator.AllocatedBytes);
            using MediaPacket packet = await reader.ReadPacketAtAsync(0, 0);
            Assert.Equal(7, packet.Data.Length);
        }

        [Theory]
        [InlineData("VP80", "vp8")]
        [InlineData("VP90", "vp9")]
        public async Task VpxUsesSharedAccessUnitsAndTheAviPresentationClock(string fourCc, string codec)
        {
            await using AviTestSource source = new(AviTestData.Build(AviIndexKind.Relative, dropped: true, fourCc: fourCc));
            MediaBufferAllocator allocator = new(1 << 20);
            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            EncodedStreamInfo stream = Assert.Single(reader.Streams);
            EncodedStreamFormat expected = codec switch
            {
                "vp8" => StreamFormats.Vp8,
                "vp9" => StreamFormats.Vp9,
                _ => throw new ArgumentOutOfRangeException(nameof(codec))
            };
            Assert.Equal(codec, stream.CodecId);
            Assert.Equal(expected, stream.Format);
            using MediaPacket packet = await reader.ReadPacketAtAsync(0, 0);
            TimeBase clock = new(1001, 30000);
            Assert.Equal(new MediaTimestamp(3, clock), packet.PresentationTime);
            Assert.Equal(new MediaDuration(2, clock), packet.Duration);
            Assert.Equal(new MediaTimestamp(5, clock), reader.GetPacketTiming(0, 1).PresentationTime);
        }

        [Theory]
        [InlineData(AviIndexKind.Relative)]
        [InlineData(AviIndexKind.Absolute)]
        [InlineData(AviIndexKind.Standard)]
        [InlineData(AviIndexKind.Super)]
        [InlineData(AviIndexKind.None)]
        public async Task EveryNativeIndexPreservesOffsetsFractionalClockAndIndependentCursors(AviIndexKind kind)
        {
            foreach (bool records in new[] { false, true })
            {
                await using AviTestSource source = new(AviTestData.Build(kind, records), 3);
                MediaBufferAllocator allocator = new(1024 * 1024);
                await using AviReader reader = await AviReader.OpenAsync(source, allocator);
                Assert.Equal("avi", reader.Info.FormatId);
                Assert.Equal(3, reader.GetPacketCount(0));
                Assert.Equal(new TimeBase(1001, 30000), reader.Streams[0].TimeBase);
                long reads = source.ReadBytes;
                ContainerPacketTiming timing = reader.GetPacketTiming(0, 2);
                Assert.Equal(new MediaTimestamp(5, new(1001, 30000)), timing.PresentationTime);
                Assert.Equal(1, timing.Duration!.Value.Value);
                Assert.Equal(1, reader.FindSeekPoint(0, new(4, new(1001, 30000)), 3)!.Value.PacketIndex);
                Assert.Equal(0, reader.FindSeekPoint(0, new(0, new(1, 1)), 3)!.Value.PacketIndex);
                Assert.Equal(reads, source.ReadBytes);
                using MediaPacket last = await reader.ReadPacketAtAsync(0, 2);
                using MediaPacket first = (await reader.ReadPacketAsync())!;
                Assert.Equal(3, first.PresentationTime!.Value.Value);
                Assert.Equal(5, last.PresentationTime!.Value.Value);
                Assert.Equal(first.Data.ToArray(), last.Data.ToArray());
                await reader.DisposeAsync();
                Assert.False(source.Disposed);
                Assert.Equal(14, allocator.AllocatedBytes);
                Assert.Equal(0xff, first.Data.Span[0]);
                first.Dispose(); last.Dispose();
                Assert.Equal(0, allocator.AllocatedBytes);
            }
        }

        [Theory]
        [InlineData(AviIndexKind.Relative)]
        [InlineData(AviIndexKind.Super)]
        [InlineData(AviIndexKind.None)]
        public async Task EmptyVideoChunksExtendThePreviousDisplayedPictureWithoutInventingPayload(AviIndexKind kind)
        {
            await using AviTestSource source = new(AviTestData.Build(kind, dropped: true));
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            Assert.Equal(3, reader.GetPacketCount(0));
            Assert.Equal(2, reader.GetPacketTiming(0, 0).Duration!.Value.Value);
            Assert.Equal(5, reader.GetPacketTiming(0, 1).PresentationTime!.Value.Value);
            Assert.Equal(4, reader.Info.StreamInfo![0].PacketIndex!.DecodeDuration!.Value.Value);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(0u)]
        [InlineData(4u)]
        public async Task ExtendedDurationUsesTheWholeMovieAndExactVideoClock(uint? extendedFrames)
        {
            byte[] bytes = AviTestData.BuildAvix(extendedFrames);
            if (extendedFrames is > 0)
            {
                int stream = bytes.AsSpan().IndexOf("strh"u8);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(stream + 40), 3);
            }
            await using AviTestSource source = new(bytes);
            await using AviReader reader = await AviReader.OpenAsync(source, new MediaBufferAllocator(1024 * 1024));
            Assert.Equal(new MediaDuration(4, new(1001, 30000)), reader.Info.DeclaredDuration);
        }

        [Fact]
        public async Task OpenDmlSuperIndexSpansAnAvixContinuationWithoutReadingTheMoviePayload()
        {
            byte[] bytes = AviTestData.BuildAvix();
            await using AviTestSource source = new(bytes, 3);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            Assert.Equal(4, reader.GetPacketCount(0));
            using MediaPacket last = await reader.ReadPacketAtAsync(0, 3);
            Assert.Equal(6, last.PresentationTime!.Value.Value);
            Assert.Equal(new byte[] { 0xff, 0xd8, 1, 2, 0xff, 0xd9, 9 }, last.Data.ToArray());
            using MediaPacket first = (await reader.ReadPacketAsync())!;
            Assert.Equal(3, first.PresentationTime!.Value.Value);
        }

        [Fact]
        public async Task TopLevelJunkKeepsNativeIndexesAndSkipsTheFillerPayload()
        {
            byte[] avi = AviTestData.BuildAvix();
            const int fillerSize = 64 * 1024 + 1;
            byte[] junk = new byte[8 + fillerSize + 1];
            "JUNK"u8.CopyTo(junk);
            BinaryPrimitives.WriteUInt32LittleEndian(junk.AsSpan(4), fillerSize);
            junk.AsSpan(8, fillerSize).Fill(0x55);
            await using AviTestSource source = new([.. avi, .. junk], 3);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                Assert.True(source.ReadBytes < fillerSize);
                Assert.Equal(4, reader.GetPacketCount(0));
                using MediaPacket last = await reader.ReadPacketAtAsync(0, 3);
                Assert.Equal(6, last.PresentationTime!.Value.Value);
                Assert.Equal(new byte[] { 0xff, 0xd8, 1, 2, 0xff, 0xd9, 9 }, last.Data.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            await using AviTestSource truncated = new([.. avi, .. junk.AsSpan(0, junk.Length - 2)]);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await AviReader.OpenAsync(truncated, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(47)]
        [InlineData(48)]
        [InlineData(49)]
        [InlineData(55)]
        public async Task OnlyTheWholeFrameRectangleCanBeOmittedInCompatibleMode(int size)
        {
            byte[] bytes = AviTestData.Build(AviIndexKind.None, streamHeaderBytes: size);
            await using AviTestSource source = new(bytes, maximumRead: 3);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await AviReader.OpenAsync(source, allocator));

            List<string> warnings = [];
            AviReaderFactory factory = new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warnings.Add });
            if (size == 48)
            {
                await using IContainerReader reader = await factory.OpenAsync(source, allocator);
                Assert.Contains("rcFrame", Assert.Single(warnings), StringComparison.Ordinal);
                Assert.Equal("mjpeg", Assert.Single(reader.Streams).CodecId);
                using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(new MediaTimestamp(3, new(1001, 30000)), packet.PresentationTime);
            }
            else
            {
                await Assert.ThrowsAsync<InvalidDataException>(async () => await factory.OpenAsync(source, allocator));
                Assert.Empty(warnings);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(128)]
        public async Task CompatibleReaderIgnoresOnlyZeroPaddingAfterTheFinalRiff(int paddingBytes)
        {
            byte[] avi = AviTestData.BuildAvix();
            byte[] padded = [.. avi, .. new byte[paddingBytes]];
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using AviTestSource strict = new(padded);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await AviReader.OpenAsync(strict, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);

            List<string> warnings = [];
            AviReaderFactory factory = new(new()
            {
                ValidationMode = MediaValidationMode.Compatible,
                WarningHandler = warnings.Add,
            });
            await using AviTestSource compatible = new(padded);
            await using (IContainerReader reader = await factory.OpenAsync(compatible, allocator))
            {
                AviReader aviReader = Assert.IsType<AviReader>(reader);
                Assert.Equal(4, aviReader.GetPacketCount(0));
                Assert.Contains("trailing zero bytes", Assert.Single(warnings), StringComparison.Ordinal);
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            padded[^1] = 1;
            await using AviTestSource malformed = new(padded);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await factory.OpenAsync(malformed, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Single(warnings);
        }

        [Theory]
        [InlineData("h264-annexb.avi")]
        [InlineData("h264-avcc.avi")]
        [InlineData("mjpeg-pcm.avi")]
        public async Task MainAndFirstStreamHeadersShareOneRead(string file)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", file));
            int start = bytes.AsSpan().IndexOf("avih"u8);
            int format = bytes.AsSpan().IndexOf("strf"u8);
            int movie = bytes.AsSpan().IndexOf("movi"u8);
            Assert.True(start > 0 && format > start && movie > format);
            List<long> offsets = [];
            await using AviTestSource source = new(bytes, onOffset: offsets.Add);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                Assert.Equal(start, Assert.Single(offsets, offset => offset >= start && offset <= format + 8));
                Assert.True(reader.GetPacketCount(0) > 0);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task IndependentInterleavedReferenceMatchesEveryPacketWithoutReadingMediaAtOpen()
        {
            string root = Path.Combine(AppContext.BaseDirectory, "Data");
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(root, "mjpeg-pcm.avi"));
            using JsonDocument reference = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(root, "mjpeg-pcm.json")));
            await using AviTestSource source = new(bytes, 67);
            MediaBufferAllocator allocator = new(1024 * 1024, MemoryPool<byte>.Shared);
            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            Assert.True(source.ReadBytes < bytes.Length / 10);
            Assert.Equal(2, reader.Streams.Count);
            Assert.Equal(new TimeBase(1, 8), reader.Streams[0].TimeBase);
            Assert.Equal(new TimeBase(1, 48000), reader.Streams[1].TimeBase);
            Assert.Equal("mjpeg", reader.Streams[0].CodecId);
            Assert.Equal("pcm", reader.Streams[1].CodecId);
            foreach (JsonElement item in reference.RootElement.GetProperty("packets").EnumerateArray())
            {
                using MediaPacket packet = (await reader.ReadPacketAsync())!;
                Assert.Equal(item.GetProperty("stream_index").GetInt32(), packet.StreamIndex);
                Assert.Equal(item.GetProperty("pts").GetInt64(), packet.PresentationTime!.Value.Value);
                Assert.Equal(item.GetProperty("dts").GetInt64(), packet.DecodeTime!.Value.Value);
                Assert.Equal(item.GetProperty("duration").GetInt64(), packet.Duration!.Value.Value);
                int offset = int.Parse(item.GetProperty("pos").GetString()!, CultureInfo.InvariantCulture);
                int size = int.Parse(item.GetProperty("size").GetString()!, CultureInfo.InvariantCulture);
                Assert.Equal(bytes.AsSpan(offset, size).ToArray(), packet.Data.ToArray());
                Assert.True(packet.IsKeyFrame);
            }
            Assert.Null(await reader.ReadPacketAsync());
            Assert.Null(await reader.ReadPacketAsync());
            await reader.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task PublicAudiovisualOperationDecodesAndEncodesBothTracksWithoutContainerSpecificExecution()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "mjpeg-pcm.avi"));
            await using AviTestSource source = new(input);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory())
                .AddVideoDecoder(new MjpegDecoderFactory()).AddAudioDecoder(new PcmDecoderFactory())
                .AddContainerWriter(new MpegTsWriterFactory()).Build();
            MediaBufferAllocator allocator = new(16 * 1024 * 1024, MemoryPool<byte>.Shared);
            using MemoryStream output = new();
            MediaProcessingResult result = await engine.ProcessAsync(source, output, "mpegts",
                [new VideoEncodingRequest(0, 0, new H264EncoderFactory(), new VideoPreparationOptions { RgbConversion = new(), MaximumWidth = 32 }),
                 new AudioEncodingRequest(1, 1, new AacEncoderFactory())], allocator);
            Assert.Equal(12, result.Tracks[0].Frames);
            Assert.Equal(72000, result.Tracks[1].SamplesPerChannel);
            Assert.True(output.Length > 0 && output.Length % 188 == 0);
            Assert.False(source.Disposed);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task AudiovisualIntervalSeeksPcmAndVideoWithoutReadingThePrecedingPayload()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "mjpeg-pcm.avi"));
            await using AviTestSource source = new(input);
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new MjpegDecoderFactory())
                .AddAudioDecoder(new PcmDecoderFactory()).AddContainerWriter(new MpegTsWriterFactory()).Build();
            MediaBufferAllocator allocator = new(16 * 1024 * 1024, MemoryPool<byte>.Shared);
            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            long openedBytes = source.ReadBytes;
            await using MediaProcessingSession operation = await engine.OpenProcessingAsync(reader,
                [new VideoEncodingRequest(0, 0, new H264EncoderFactory(), new VideoPreparationOptions { RgbConversion = new() }),
                 new AudioEncodingRequest(1, 1, new AacEncoderFactory())], allocator,
                new() { Selection = new(new(1000, new(1, 1000)), new(1500, new(1, 1000))) });
            using MemoryStream output = new();
            await using IContainerWriter writer = new MpegTsWriterFactory().Create(output, operation.Streams, allocator);
            MediaProcessingResult result = await operation.WriteAsync(writer);
            Assert.Equal(4, result.Tracks[0].Frames);
            Assert.Equal(24000, result.Tracks[1].SamplesPerChannel);
            Assert.True(source.ReadBytes - openedBytes < input.Length / 2);
        }

        [Fact]
        public async Task MalformedExtentsIndexAddressesAndAllocationFailuresReleaseAllOwnedStorage()
        {
            byte[] valid = AviTestData.Build(AviIndexKind.Relative);
            for (int length = 0; length < valid.Length; length += 7)
            {
                await using AviTestSource source = new(valid[..length]);
                MediaBufferAllocator allocator = new(1024 * 1024);
                await Assert.ThrowsAsync<InvalidDataException>(async () => await AviReader.OpenAsync(source, allocator));
                Assert.Equal(0, allocator.AllocatedBytes);
            }
            foreach (AviIndexKind kind in Enum.GetValues<AviIndexKind>())
            {
                await using AviTestSource source = new(AviTestData.Build(kind));
                MediaBufferAllocator allocator = new(4097);
                await Assert.ThrowsAsync<MediaMemoryLimitException>(async () => await AviReader.OpenAsync(source, allocator));
                Assert.Equal(0, allocator.AllocatedBytes);
            }
            byte[] bad = valid.ToArray();
            int old = bad.AsSpan().IndexOf("idx1"u8);
            BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(old + 16), uint.MaxValue);
            await using AviTestSource damaged = new(bad);
            MediaBufferAllocator budget = new(1024 * 1024);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await AviReader.OpenAsync(damaged, budget));
            Assert.Equal(0, budget.AllocatedBytes);
        }
    }
}
