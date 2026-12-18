// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Mp2;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Streaming.Hls;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.IO;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaMp2Tests(Xunit.Abstractions.ITestOutputHelper output)
    {
        [Theory]
        [InlineData(true, null)]
        [InlineData(false, 1)]
        public async Task SelectingVideoDoesNotWaitForLateOrMissingLayerTwoAudio(bool hasAudio, int? streamIndex)
        {
            byte[] audio = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp2", "joint.mp2"));
            byte[] sound = MpegTrack(4, "A_MPEG/L2"u8, 48000, 2);
            byte[] video = MatroskaVideoTestData.Track(7, "V_VP8", 40_000_000);
            byte[] picture = Block(track: 7, payload: [0x51, .. new byte[2047]]);
            byte[] tail = hasAudio ? Block(track: 4, payload: audio[..Mp2FrameHeader.Read(audio).FrameBytes]) : [];
            byte[] file = Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, [.. sound, .. video]),
                Cluster([Unsigned(0xE7, 0), .. Enumerable.Repeat(picture, 32), tail]));
            IContainerReaderFactory factory = new MatroskaReaderFactory();
            if (hasAudio)
            {
                MediaBufferAllocator budget = new(256 * 1024);
                using FragmentedReadStream full = new(file, 1);
                await using StreamByteSource input = new(full);
                await using (IContainerReader reader = await factory.OpenAsync(input, budget))
                {
                    output.WriteLine($"All tracks read {full.AsyncReads} bytes and retained {budget.AllocatedBytes} bytes.");
                    Assert.Equal(file.Length, full.AsyncReads);
                    Assert.False(reader.Streams[0].Configuration.IsEmpty);
                }
                Assert.Equal(0, budget.AllocatedBytes);
            }
            MediaBufferAllocator allocator = new(8192);
            using FragmentedReadStream pipe = new(file, 1);
            await using StreamByteSource source = new(pipe);
            await using (IContainerReader reader = await factory.OpenSelectedAsync(source, allocator, new(MediaKind.Video, streamIndex)))
            {
                output.WriteLine($"Video read {pipe.AsyncReads} bytes and retained {allocator.AllocatedBytes} bytes.");
                Assert.True(pipe.AsyncReads < picture.Length);
                Assert.Equal(2, reader.Streams.Count);
                Assert.True(reader.Streams[0].Configuration.IsEmpty);
                using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(1, packet.StreamIndex);
                Assert.Equal(2048, packet.Data.Length);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(null, 0)]
        [InlineData(1, 1)]
        public async Task OnlySelectedAudioNeedsAMpegHeader(int? requested, int selected)
        {
            byte[] audio = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp2", "joint.mp2"));
            byte[] frame = audio[..Mp2FrameHeader.Read(audio).FrameBytes];
            byte[] tracks = [.. MpegTrack(4, "A_MPEG/L2"u8, 48000, 2), .. MpegTrack(7, "A_MPEG/L2"u8, 48000, 2)];
            byte[] file = Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, tracks),
                Cluster(Unsigned(0xE7, 0), Block(track: (byte)(4 + selected * 3), payload: frame)));
            await using StreamByteSource source = new(new MemoryStream(file));
            MediaBufferAllocator allocator = new(8192);
            MatroskaReaderFactory factory = new();
            await using (IContainerReader reader = await factory.OpenSelectedAsync(source, allocator, new(MediaKind.Audio, requested)))
            {
                Assert.Equal(frame[..Mp2FrameHeader.HeaderBytes], reader.Streams[selected].Configuration.ToArray());
                Assert.True(reader.Streams[1 - selected].Configuration.IsEmpty);
                using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(selected, packet.StreamIndex);
                Assert.Equal(frame, packet.Data.ToArray());
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(2, 88)]
        [InlineData(27, 1152)]
        public async Task MillisecondBlockEndFallsOnTheLayerTwoSampleGrid(int milliseconds, int samples)
        {
            byte[] audio = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp2", "joint.mp2"));
            audio[2] &= 0xF3;
            Mp2FrameHeader header = Mp2FrameHeader.Read(audio);
            Assert.Equal(44100, header.SampleRate);
            byte[] track = MpegTrack(1, "A_MPEG/L2"u8, header.SampleRate, header.ChannelCount);
            byte[] group = Field(0xA0, [.. Block(0xA1, flags: 0, payload: audio[..header.FrameBytes]),
                .. Unsigned(0x9B, (ulong)milliseconds)]);
            byte[] file = Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, track), Cluster(Unsigned(0xE7, 0), group));
            MediaBufferAllocator allocator = new(256 * 1024);
            await using ReadOnlyMemoryByteSource source = new(file);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                Assert.Equal(new MediaDuration(samples, new(1, 44100)), reader.GetPacketTiming(0, 0).Duration);
            }
            await using StreamByteSource pipe = new(new MemoryStream(file));
            await using (MatroskaSequentialReader reader = await MatroskaSequentialReader.OpenAsync(pipe, allocator))
            {
                using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(new MediaDuration(samples, new(1, 44100)), packet.Duration);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task IndexedHlsPreservesLacedLayerTwoPacketsAcrossOutOfOrderRequests()
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            (byte[] input, byte[] pair) = await VideoWithAudioAsync(allocator, copy: true);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MpegTsReaderFactory()).Build();
            await using ReadOnlyMemoryByteSource bytes = new(input);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(bytes, allocator))
            {
                HlsVodPlan plan = await HlsVodPlanner.CreateAsync(reader, allocator, new()
                {
                    AudioStreamIndex = 1,
                    Planning = new() { TargetDuration = new(48, new(1, 1000)) }
                });
                Assert.Equal(2, plan.Segments.Count);
                Assert.True(plan.CopiesAudio);
                Assert.Contains("mp4a.6B", await plan.CreateMasterPlaylistAsync("video.m3u8"));
                foreach (int number in new[] { 1, 0, 1 })
                {
                    using MemoryStream output = new();
                    await plan.WriteSegmentAsync(number, output);
                    Assert.InRange(output.Length, 188, plan.Segments[number].Size.MaximumBytes!.Value);
                    await using ReadOnlyMemoryByteSource segment = new(output.ToArray());
                    await using ContainerSession ts = await engine.OpenContainerAsync(segment, allocator, new());
                    int stream = ts.Streams.Single(item => item.CodecId == "mp2").StreamIndex;
                    using MemoryStream payload = new();
                    while (await ts.ReadPacketAsync() is MediaPacket packet)
                    {
                        using (packet)
                        {
                            if (packet.StreamIndex == stream) { payload.Write(packet.Data.Span); }
                        }
                    }
                    Assert.Equal(pair, payload.ToArray());
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task RegisteredDecoderPreservesOffsetGapAndShortFinalPacketWhenPreparingAac()
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            (byte[] input, _) = await VideoWithAudioAsync(allocator, copy: false);
            MediaEngine engine = new MediaEngineBuilder().AddAudioDecoder(new Mp2DecoderFactory()).Build();
            await using ReadOnlyMemoryByteSource bytes = new(input);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(bytes, allocator))
            {
                HlsVodPlan plan = await HlsVodPlanner.CreateAsync(reader, allocator, new()
                {
                    AudioStreamIndex = 1,
                    AacPreparation = new(engine),
                    Planning = new() { TargetDuration = new(48, new(1, 1000)) }
                });
                Assert.Equal(2, plan.Segments.Count);
                Assert.True(plan.CopiesVideo);
                Assert.False(plan.CopiesAudio);
                HlsAacEncoding encoding = Assert.IsType<HlsAacEncoding>(plan.AudioEncoding);
                Assert.Equal(new MediaTimestamp(10, new(1, 1000)), encoding.Presentation.Start);
                Assert.Equal(new MediaTimestamp(64, new(1, 1000)), encoding.Presentation.End);
                Assert.Contains("mp4a.40.2", plan.Codecs);
                foreach (int number in new[] { 1, 0, 1 })
                {
                    HlsMediaSegment converted = await plan.WriteSegmentAsync(number, Stream.Null);
                    Assert.True(plan.Segments[number].Size.MaximumBytes >= converted.ByteLength);
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task<(byte[] Input, byte[] Pair)> VideoWithAudioAsync(MediaBufferAllocator allocator, bool copy)
        {
            byte[] audio = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp2", "joint.mp2"));
            Mp2FrameHeader header = Mp2FrameHeader.Read(audio);
            Assert.Equal(48000, header.SampleRate);
            byte[] pair = audio[..(2 * header.FrameBytes)];
            await using (ReadOnlyMemoryByteSource source = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4")))
            await using (Mp4Reader mp4 = await Mp4Reader.OpenAsync(source, allocator))
            {
                using MediaPacket idr = await mp4.ReadPacketAtAsync(0, 0);
                byte[] video = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 17), .. Unsigned(0x83, 1),
                    .. Field(0x86, "V_MPEG4/ISO/AVC"u8), .. Field(0x63A2, mp4.Streams[0].Configuration.Span),
                    .. Unsigned(0x23E383, 48000000), .. Field(0xE0, [.. Unsigned(0xB0, 64), .. Unsigned(0xBA, 48)])]);
                byte[] sound = MpegTrack(2, "A_MPEG/L2"u8, header.SampleRate, header.ChannelCount);
                byte[] picture = Block(payload: idr.Data.ToArray());
                byte[] lace = Block(track: 2, flags: 0x84, payload: [1, .. pair]);
                byte[] tail = Field(0xA0, [.. Block(0xA1, track: 2, flags: 0, payload: audio[..header.FrameBytes]),
                    .. Unsigned(0x9B, 4)]);
                byte[] input = copy
                    ? Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, [.. video, .. sound]),
                        Cluster(Unsigned(0xE7, 0), picture, lace), Cluster(Unsigned(0xE7, 48), picture, lace))
                    : Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, [.. video, .. sound]),
                        Cluster(Unsigned(0xE7, 0), picture), Cluster(Unsigned(0xE7, 10), Block(track: 2, payload: audio[..header.FrameBytes])),
                        Cluster(Unsigned(0xE7, 48), picture), Cluster(Unsigned(0xE7, 60), tail));
                return (input, pair);
            }
        }

        [Fact]
        public async Task LacedLayer2FramesHaveNativeConfigurationAndSeekableSampleTiming()
        {
            byte[] audio = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp2", "joint.mp2"));
            Mp2FrameHeader header = Mp2FrameHeader.Read(audio);
            int bytes = header.FrameBytes;
            Assert.Equal(bytes, Mp2FrameHeader.Read(audio.AsSpan(bytes)).FrameBytes);
            byte[] track = MpegTrack(1, "A_MPEG/L2"u8, header.SampleRate, header.ChannelCount);
            byte[] file = Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, track),
                Cluster(Unsigned(0xE7, 0), Block(flags: 0x84, payload: [1, .. audio.AsSpan(0, 2 * bytes)])));
            MediaBufferAllocator allocator = new(256 * 1024);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddAudioDecoder(new Mp2DecoderFactory()).Build();
            await using EbmlElementTestSource source = new(file);
            MediaTimestamp second = new(Mp2FrameHeader.SamplesPerFrame, new(1, header.SampleRate));
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                EncodedStreamInfo stream = Assert.Single(reader.Streams);
                Assert.Equal(Mp2FrameHeader.CodecId, stream.CodecId);
                Assert.Equal(StreamFormats.Mp2, stream.Format);
                Assert.Equal(audio[..Mp2FrameHeader.HeaderBytes], stream.Configuration.ToArray());
                Assert.Equal(2, reader.GetPacketCount(0));
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, 1);
                Assert.Equal(second, packet.PresentationTime);
                Assert.Equal(audio[bytes..(2 * bytes)], packet.Data.ToArray());
            }
            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), streamIndex: null))
            {
                using AudioFrame first = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
                using AudioFrame expected = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
                Assert.Equal(Mp2FrameHeader.SamplesPerFrame, first.SamplesPerChannel);
                await using StreamByteSource pipe = new(new MemoryStream(file));
                await using AudioSession linear = await engine.OpenAudioAsync(pipe);
                using AudioFrame a = Assert.IsType<AudioFrame>(await linear.ReadFrameAsync());
                using AudioFrame b = Assert.IsType<AudioFrame>(await linear.ReadFrameAsync());
                Assert.Equal(first.GetPlane(0).ToArray(), a.GetPlane(0).ToArray());
                Assert.Equal(expected.GetPlane(0).ToArray(), b.GetPlane(0).ToArray());
                Assert.Equal(second, b.Timestamp);
                Assert.Null(await linear.ReadFrameAsync());

                await session.SeekAsync(second);
                using AudioFrame actual = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
                Assert.Equal(second, actual.Timestamp);
                Assert.Equal(expected.GetPlane(0).ToArray(), actual.GetPlane(0).ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task FirstHeadersPreserveEarlierPacketsAndDoNotRequireTheEntireSource()
        {
            byte[] mp2 = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp2", "joint.mp2"));
            byte[] mp3 = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp3", "crc-48000-2.mp3"));
            int size = Mp2FrameHeader.Read(mp2).FrameBytes;
            byte[] first = mp2[..size];
            byte[] second = mp2[size..(2 * size)];
            byte[] third = mp3[..Mp3FrameHeader.Read(mp3.AsSpan(0, Mp3FrameHeader.HeaderBytes)).FrameBytes];
            byte[] tail = Block(track: 5, payload: new byte[65536]);
            byte[] file = Document(Field(0x1549A966, InfoFields),
                Field(0x1654AE6B, [.. NativeTrack(), .. MpegTrack(4, "A_MPEG/L2"u8, 48000, 2), .. MpegTrack(7, "A_MPEG/L3"u8, 48000, 2)]),
                Cluster(Unsigned(0xE7, 0), Block(track: 5), Block(track: 4, flags: 0x84, payload: [1, .. first, .. second]),
                    Block(track: 7, payload: third), tail));
            MediaBufferAllocator allocator = new(256 * 1024);
            await using EbmlElementTestSource source = new(file) { Length = null, MaximumRead = 11 };
            await using (MatroskaSequentialReader reader = await MatroskaSequentialReader.OpenAsync(source, allocator))
            {
                Assert.True(source.BytesRead < file.Length - 65536);
                Assert.Equal(first[..Mp2FrameHeader.HeaderBytes], reader.Streams[1].Configuration.ToArray());
                Assert.Equal(third[..Mp3FrameHeader.HeaderBytes], reader.Streams[2].Configuration.ToArray());
                long before = source.BytesRead;
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await reader.ReadPacketAsync(new CancellationToken(true)));
                foreach ((int index, byte[] payload) in new[] { (0, new byte[] { 0xAB }), (1, first), (1, second), (2, third) })
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                    Assert.Equal(index, packet.StreamIndex);
                    Assert.Equal(payload, packet.Data.ToArray());
                }
                Assert.Equal(before, source.BytesRead);
                using MediaPacket last = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                Assert.Equal(65536, last.Data.Length);
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            await using (MatroskaSequentialReader unopened = await MatroskaSequentialReader.OpenAsync(source, allocator))
            {
                Assert.Equal(3, unopened.Streams.Count);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task FirstFrameFailureAndBudgetExhaustionReleaseQueuedPackets()
        {
            byte[] file = Document(Field(0x1549A966, InfoFields),
                Field(0x1654AE6B, [.. NativeTrack(), .. MpegTrack(1, "A_MPEG/L2"u8, 48000, 2)]),
                Cluster(Unsigned(0xE7, 0), Block(track: 5, payload: new byte[8192]), Block(track: 1, payload: [0])));
            await using EbmlElementTestSource source = new(file) { Length = null };
            MediaBufferAllocator allocator = new(65536);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await MatroskaSequentialReader.OpenAsync(source, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
            MediaBufferAllocator small = new(12288);
            await Assert.ThrowsAsync<MediaMemoryLimitException>(async () => await MatroskaSequentialReader.OpenAsync(source, small));
            Assert.Equal(0, small.AllocatedBytes);
        }
    }
}
