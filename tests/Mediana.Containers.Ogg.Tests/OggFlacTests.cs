// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Mediana.Codecs.Flac;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats;

namespace Mediana.Containers.Ogg.Tests
{
    public class OggFlacTests
    {
        private static readonly byte[] First = Convert.FromHexString("fff86a08000f0a00ffd63e78");
        private static readonly byte[] Second = Convert.FromHexString("fff86a08010f1f00004a433a");
        private static readonly byte[] Last = Convert.FromHexString("fff86a0802061f00ffb04891");

        [Theory]
        [InlineData(0, 112)]
        [InlineData(2, 0)]
        public async Task ChainedLinksExposeMetadataAndDecodeFromIndexedPackets(ushort headerCount, long origin)
        {
            byte[] firstLink = Link(headerCount, origin, includeComment: true);
            byte[] secondLink = Link(1, 0, includeComment: false);
            await using OggTestSource source = new([.. firstLink, .. secondLink], 17);
            MediaBufferAllocator allocator = new(1024 * 1024);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new OggReaderFactory())
                .AddAudioDecoder(new FlacDecoderFactory()).Build();
            MediaInfo probe = await engine.ProbeAsync(source);
            ContainerInfo container = Assert.IsType<ContainerInfo>(probe.Container);
            Assert.Equal(2, probe.Streams.Count);
            Assert.Equal(StreamFormats.FlacFrame, probe.Streams[0].Format);
            Assert.Null(container.DeclaredDuration);
            Assert.Equal(39, container.StreamInfo![0].DeclaredDuration!.Value.Value);
            Assert.Equal(39, container.StreamInfo[1].DeclaredDuration!.Value.Value);
            Assert.Contains(container.StreamInfo[0].Tags!, tag => tag.Name == "TITLE" && tag.Values[0] == "FLAC in Ogg");
            Assert.Empty(container.StreamInfo[1].Tags!);
            AudioStreamMetadata metadata = Assert.IsType<AudioStreamMetadata>(probe.StreamMetadata[0]);
            Assert.Equal(48000, metadata.SampleRate);
            Assert.Equal(16, metadata.BitsPerSample);
            Assert.Equal(["front-center"], metadata.ChannelOrder);

            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), 0))
            {
                Assert.True(session.CanSeek);
                await ReadFrameAsync(session, origin, 16, -42);
                await ReadFrameAsync(session, origin + 16, 16, 74);
                await ReadFrameAsync(session, origin + 32, 7, -80);
                Assert.Null(await session.ReadFrameAsync());

                await session.SeekAsync(new(origin + 22, new(1, 48000)));
                await ReadFrameAsync(session, origin + 16, 16, 74);
                await ReadFrameAsync(session, origin + 32, 7, -80);
                Assert.Null(await session.ReadFrameAsync());
                await session.SeekAsync(new(origin, new(1, 48000)));
                await ReadFrameAsync(session, origin, 16, -42);
            }
            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), 1))
            {
                await session.SeekAsync(new(36, new(1, 48000)));
                await ReadFrameAsync(session, 32, 7, -80);
                Assert.Null(await session.ReadFrameAsync());
            }
            Assert.Equal(0, source.Position);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(2, 0, 32, 39)]
        [InlineData(1, 8, 32, 39)]
        [InlineData(1, 0, 31, 39)]
        [InlineData(1, 0, 32, 38)]
        public async Task InvalidHeaderCountsAndGranulesAreRejected(ushort headerCount, long metadataGranule,
            long audioGranule, long finalGranule)
        {
            byte[] data = [
                .. Page(2, 0, 0, Identification(headerCount)),
                .. Page(0, metadataGranule, 1, [0x81, 0, 0, 0]),
                .. Page(0, audioGranule, 2, First, Second),
                .. Page(4, finalGranule, 3, Last)];
            await using OggTestSource source = new(data);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await Assert.ThrowsAsync<InvalidDataException>(() => OggReader.OpenAsync(source, allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task UnversionedFlacReadsMetadataAndSeeksFromIndexedAudioInCompatibleMode(bool sharedPage)
        {
            byte[] file = Unversioned(sharedPage, endFlag: 4);
            await using OggTestSource source = new(file, 17);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await Assert.ThrowsAsync<NotSupportedException>(() => OggReader.OpenAsync(source, allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);

            List<string> diagnostics = [];
            OggReadOptions options = Compatible(diagnostics);
            await using (OggReader reader = await OggReader.OpenAsync(source, allocator, options))
            {
                Assert.Single(diagnostics);
                Assert.Equal(39, reader.Info.DeclaredDuration!.Value.Value);
                Assert.Equal(3, reader.GetPacketCount(0));
                Assert.Contains(reader.Info.StreamInfo![0].Tags!, tag => tag.Name == "TITLE" && tag.Values[0] == "FLAC in Ogg");
            }
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new OggReaderFactory(options))
                .AddAudioDecoder(new FlacDecoderFactory()).Build();
            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), 0))
            {
                Assert.Equal(2, diagnostics.Count);
                await ReadFrameAsync(session, 0, 16, -42);
                await session.SeekAsync(new(35, new(1, 48000)));
                await ReadFrameAsync(session, 32, 7, -80);
                Assert.Null(await session.ReadFrameAsync());
                await session.SeekAsync(new(16, new(1, 48000)));
                await ReadFrameAsync(session, 16, 16, 74);
                await ReadFrameAsync(session, 32, 7, -80);
                Assert.Null(await session.ReadFrameAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task CompatibleModeStillRejectsMissingEndAndInterleavedVersionOneHeaders()
        {
            List<string> diagnostics = [];
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using OggTestSource missingEnd = new(Unversioned(sharedPage: true, endFlag: 0));
            await Assert.ThrowsAsync<InvalidDataException>(() => OggReader.OpenAsync(missingEnd, allocator, Compatible(diagnostics)).AsTask());
            Assert.Single(diagnostics);
            byte[] versionOne = [
                .. Page(2, 0, 0, Identification(1)),
                .. Page(4, 39, 1, [0x81, 0, 0, 0], First, Second, Last)];
            await using OggTestSource interleaved = new(versionOne);
            await Assert.ThrowsAsync<InvalidDataException>(() => OggReader.OpenAsync(interleaved, allocator, Compatible(diagnostics)).AsTask());
            Assert.Single(diagnostics);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static OggReadOptions Compatible(List<string> diagnostics) => new()
        {
            ValidationMode = MediaValidationMode.Compatible,
            WarningHandler = diagnostics.Add
        };

        private static byte[] Unversioned(bool sharedPage, byte endFlag)
        {
            byte[] streamInfo = Identification(0)[13..];
            byte[] comments = Comments();
            comments[0] |= 0x80;
            byte[] headers = Page(2, 0, 0, "fLaC"u8.ToArray());
            return sharedPage
                ? [.. headers, .. Page(0, 16, 1, streamInfo, comments, First), .. Page(endFlag, 39, 2, Second, Last)]
                : [.. headers, .. Page(0, 0, 1, streamInfo, comments), .. Page(endFlag, 39, 2, First, Second, Last)];
        }

        private static byte[] Link(ushort count, long origin, bool includeComment)
        {
            byte[] metadata = includeComment
                ? Page(0, 0, 1, Comments(), [0x81, 0, 0, 0])
                : Page(0, 0, 1, [0x81, 0, 0, 0]);
            return [.. Page(2, 0, 0, Identification(count)), .. metadata, .. Page(4, origin + 39, 2, First, Second, Last)];
        }

        private static byte[] Identification(ushort count)
        {
            byte[] packet = new byte[51];
            "\u007fFLAC"u8.CopyTo(packet);
            packet[5] = 1;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(7), count);
            "fLaC"u8.CopyTo(packet.AsSpan(9));
            packet[16] = 34;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(17), 16);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(19), 16);
            BinaryPrimitives.WriteUInt64BigEndian(packet.AsSpan(27), (48000UL << 44) | (15UL << 36) | 39);
            return packet;
        }

        private static byte[] Comments()
        {
            ReadOnlySpan<byte> vendor = "test"u8;
            ReadOnlySpan<byte> title = "TITLE=FLAC in Ogg"u8;
            byte[] block = new byte[16 + vendor.Length + title.Length];
            block[0] = 4;
            block[3] = checked((byte)(block.Length - 4));
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(4), vendor.Length);
            vendor.CopyTo(block.AsSpan(8));
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(8 + vendor.Length), 1);
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(12 + vendor.Length), title.Length);
            title.CopyTo(block.AsSpan(16 + vendor.Length));
            return block;
        }

        private static byte[] Page(byte flags, long granule, uint sequence, params byte[][] packets)
        {
            return OggPacketTests.Page(flags, granule, 123, sequence, packets.Select(packet => checked((byte)packet.Length)).ToArray(),
                packets.SelectMany(packet => packet).ToArray());
        }

        private static async Task ReadFrameAsync(AudioSession session, long timestamp, int samples, int value)
        {
            using AudioFrame frame = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
            Assert.Equal(new MediaTimestamp(timestamp, new(1, 48000)), frame.Timestamp);
            Assert.Equal(samples, frame.SamplesPerChannel);
            Assert.All(MemoryMarshal.Cast<byte, int>(frame.GetPlane(0).Span).ToArray(), sample => Assert.Equal(value << 16, sample));
        }
    }
}
