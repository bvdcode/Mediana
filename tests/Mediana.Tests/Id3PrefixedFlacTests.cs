// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Flac;
using Mediana.Containers;
using Mediana.Containers.Flac;
using Mediana.Containers.Mp3;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Images.Metadata;
using Mediana.IO;

namespace Mediana.Tests
{
    public class Id3PrefixedFlacTests
    {
        private static readonly byte[] Cover = [8, 7, 6, 5, 4];

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, false, true)]
        [InlineData(false, true, true)]
        [InlineData(false, false, false)]
        public async Task SignatureAfterId3SelectsFlacAndReplaysTheCompleteInput(bool randomAccess, bool footer, bool trailing)
        {
            byte[] tag = CreateTag(footer, includePicture: false);
            byte[] trailer = trailing ? CreateTrailer() : [];
            byte[] file = [.. tag, .. FlacFile(FlacDecoderTestInput.Constant()), .. trailer];
            MediaEngine engine = CreateEngine();
            await using IByteSource probeSource = OpenSource(file, randomAccess);
            MediaInfo info = await engine.ProbeAsync(probeSource);
            ContainerInfo container = Assert.IsType<ContainerInfo>(info.Container);
            Assert.Equal("flac", container.FormatId);
            Assert.Contains(container.Tags!, item => item.Namespace == "id3v2" && item.Name == "TIT2" && item.Values[0] == "Tagged FLAC");
            Assert.Contains(container.Tags!, item => item.Namespace == "vorbis" && item.Name == "TITLE" && item.Values[0] == "Native FLAC");
            if (randomAccess && trailing)
            {
                Assert.Contains(container.Tags!, item => item.Namespace == "id3v1" && item.Name == "title" && item.Values[0] == "Trailing title");
            }

            await using IByteSource source = OpenSource(file, randomAccess);
            await using AudioSession session = await engine.OpenAudioAsync(source);
            using AudioFrame frame = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
            Assert.Equal(16, frame.SamplesPerChannel);
            Assert.Equal(48000, frame.Format.SampleRate);
            Assert.True(frame.GetPlane(0).Span.IndexOfAnyExcept((byte)0) < 0);
            Assert.Null(await session.ReadFrameAsync());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task TrailerLookaheadPreservesPacketsEvenWhenEachReadReturnsOneByte(bool hasTrailer)
        {
            byte[] leading = CreateTag(footer: false, includePicture: false);
            byte[] frame = FlacDecoderTestInput.Constant();
            byte[] trailing = hasTrailer ? CreateTrailer() : [];
            await using ShortReadSource source = new([.. leading, .. FlacFile(frame), .. trailing]);
            MediaBufferAllocator allocator = new(32768);
            await using (FlacReader reader = await FlacReader.OpenAsync(source, allocator, new() { PacketBytes = 1 }))
            {
                List<byte> actual = [];
                while (await reader.ReadPacketAsync() is MediaPacket packet)
                {
                    using (packet)
                    {
                        actual.Add(Assert.Single(packet.Data.ToArray()));
                    }
                }
                Assert.Equal(frame, actual);
                Assert.Equal(hasTrailer, reader.Info.Tags!.Any(item => item.Namespace == "id3v1" && item.Values[0] == "Trailing title"));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task DirectFlacReaderExposesBothPictureSourcesWithoutChangingTheAudioOffset()
        {
            byte[] tag = CreateTag(footer: false, includePicture: true);
            byte[] frame = FlacDecoderTestInput.Constant();
            byte[] flac = FlacTestInput.File(frame, (0, FlacTestInput.StreamInfo()), (6, FlacTestInput.Picture()));
            MediaBufferAllocator allocator = new(32768);
            await using ShortReadSource source = new([.. tag, .. flac]);
            await using (FlacReader reader = await FlacReader.OpenAsync(source, allocator))
            {
                Assert.Equal(tag.Length + flac.Length - frame.Length, reader.AudioOffset);
                Assert.Equal(2, reader.Pictures.Count);
                Assert.Equal(32u, reader.Pictures[0].Width);
                Assert.Equal(0u, reader.Pictures[1].Width);
                using MediaBuffer nativeCover = reader.ReadPicture(0);
                using MediaBuffer id3Cover = reader.ReadPicture(1);
                Assert.Equal(new byte[] { 1, 2, 3, 4 }, nativeCover.Memory.ToArray());
                Assert.Equal(Cover, id3Cover.Memory.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }

        [Fact]
        public async Task RandomAccessChecksTheProbeLimitAndReadsAtTheExactTagBoundary()
        {
            byte[] tag = CreateTag(footer: false, includePicture: true);
            byte[] file = [.. tag, .. FlacFile(FlacDecoderTestInput.Constant())];
            MediaEngine engine = CreateEngine();
            MediaBufferAllocator allocator = new(32768);
            await using TrackingRandomAccessSource limited = new(file, maxRead: 7);
            await Assert.ThrowsAsync<NotSupportedException>(async () =>
                await engine.OpenContainerAsync(limited, allocator, new() { MaxProbeBytes = tag.Length + 3 }));
            Assert.All(limited.Reads, read => Assert.True(read.Offset + read.Length <= 10));
            Assert.Equal(0, allocator.AllocatedBytes);

            await using TrackingRandomAccessSource source = new(file, maxRead: 7);
            await using (ContainerSession session = await engine.OpenContainerAsync(source, allocator,
                new() { MaxProbeBytes = tag.Length + 4 }))
            {
                Assert.Equal("flac", session.Info.FormatId);
                Assert.Equal((0L, 4), source.Reads[0]);
                Assert.Equal((4L, 6), source.Reads[1]);
                Assert.Equal(((long)tag.Length, 4), source.Reads[2]);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }

        [Fact]
        public async Task TaggedMp3StillSelectsMpegAudioAndExposesId3Text()
        {
            byte[] tag = CreateTag(footer: true, includePicture: false);
            await using ShortReadSource source = new([.. tag, .. Mp3TestInput.Frame()]);
            MediaInfo info = await CreateEngine().ProbeAsync(source);
            ContainerInfo container = Assert.IsType<ContainerInfo>(info.Container);
            Assert.Equal("mp3", container.FormatId);
            Assert.Contains(container.Tags!, item => item.Namespace == "id3v2" && item.Name == "TIT2");
            Assert.False(source.IsDisposed);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task TruncatedId3IsRejectedWithoutLeakingProbeBuffers(bool randomAccess)
        {
            byte[] tag = CreateTag(footer: false, includePicture: true);
            await using IByteSource source = OpenSource(tag[..^1], randomAccess);
            MediaBufferAllocator allocator = new(32768);
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
                await CreateEngine().OpenContainerAsync(source, allocator, new()));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public async Task ConsecutiveTagsShareTheProbeBudgetAndPreserveTheFollowingSignature(bool random, bool flac)
        {
            byte[] first = CreateTag(footer: false, includePicture: true);
            byte[] second = CreateTag(footer: true, includePicture: false);
            byte[] audio = flac ? FlacFile(FlacDecoderTestInput.Constant()) : Mp3TestInput.Frame();
            byte[] file = [.. first, .. second, .. audio];
            int required = first.Length + second.Length + 4;
            MediaEngine engine = CreateEngine();
            MediaBufferAllocator allocator = new(65536);
            await using IByteSource limited = OpenSource(file, random);
            await Assert.ThrowsAsync<NotSupportedException>(async () =>
                await engine.OpenContainerAsync(limited, allocator, new() { MaxProbeBytes = required - 1 }));
            Assert.Equal(0, allocator.AllocatedBytes);

            await using IByteSource source = OpenSource(file, random);
            await using (ContainerSession session = await engine.OpenContainerAsync(source, allocator, new() { MaxProbeBytes = required }))
            {
                Assert.Equal(flac ? "flac" : "mp3", session.Info.FormatId);
                Assert.Equal(2, session.Info.Tags!.Count(tag => tag.Name == "TIT2"));
                using MediaBuffer picture = await session.ReadPictureAsync(0);
                Assert.Equal(Cover, picture.Memory.ToArray());
                using MediaPacket? packet = await session.ReadPacketAsync();
                Assert.NotNull(packet);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task LaterTagsCannotResetMetadataLimitsOrLeakEarlierPictures()
        {
            byte[] tag = CreateTag(footer: false, includePicture: true);
            byte[] data = [.. tag, .. tag, .. Mp3TestInput.Frame()];
            MediaBufferAllocator allocator = new(65536);
            Mp3ReadOptions[] limits =
            [
                new() { MaxMetadataBytes = 2 * tag.Length - 1 },
                new() { MaxMetadataFrames = 3 },
                new() { MaxPictures = 1 }
            ];
            foreach (Mp3ReadOptions options in limits)
            {
                await using ShortReadSource source = new(data);
                await Assert.ThrowsAsync<NotSupportedException>(async () =>
                    await Mp3Reader.OpenAsync(source, allocator, options));
                Assert.Equal(0, allocator.AllocatedBytes);
            }
        }

        private static byte[] CreateTag(bool footer, bool includePicture)
        {
            int version = footer ? 4 : 3;
            byte[] title = Mp3TestInput.MetadataFrame("TIT2", [0, .. "Tagged FLAC"u8], version);
            byte[] body = includePicture
                ? [.. title, .. Mp3TestInput.MetadataFrame("APIC", Mp3TestInput.Picture(Cover, encoding: 0), version), .. new byte[5000]]
                : title;
            return Mp3TestInput.Tag(version, body, footer ? 0x10 : 0);
        }

        private static byte[] CreateTrailer()
        {
            byte[] trailer = new byte[128];
            "TAGTrailing title"u8.CopyTo(trailer);
            return trailer;
        }

        private static byte[] FlacFile(byte[] frame) => FlacTestInput.File(frame,
            (0, FlacTestInput.StreamInfo(minimum: 16, maximum: 16, channels: 1, samples: 16)),
            (4, FlacTestInput.Comments("TITLE=Native FLAC")));

        private static MediaEngine CreateEngine() => new MediaEngineBuilder()
            .AddContainer(new Mp3ReaderFactory()).AddContainer(new FlacReaderFactory())
            .AddAudioDecoder(new FlacDecoderFactory()).AddImageInspector(new PcxMetadataReader()).Build();

        private static IByteSource OpenSource(byte[] data, bool randomAccess) =>
            randomAccess ? new TrackingRandomAccessSource(data, maxRead: 7) : new ShortReadSource(data);
    }
}
