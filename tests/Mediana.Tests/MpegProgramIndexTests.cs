// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;
using Mediana.Codecs;
using Mediana.Codecs.Mp2;
using Mediana.Codecs.Mpeg2;
using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Tests
{
    public class MpegProgramIndexTests
    {
        private static string Data => Path.Combine(AppContext.BaseDirectory, "Data");

        [Fact]
        public async Task IndexedReaderPreservesPacketBoundariesAndSequentialCursor()
        {
            byte[] program = await File.ReadAllBytesAsync(Path.Combine(Data, "Mpeg1Video", "ipb.mpg"));
            await using TrackingRandomAccessSource source = new(program, maxRead: 19);
            MediaBufferAllocator allocator = new(1 << 20);
            await using IContainerReader reader = await new MpegPsReaderFactory().OpenAsync(source, allocator);
            IIndexedVideoPresentationReader indexed = Assert.IsAssignableFrom<IIndexedVideoPresentationReader>(reader);
            EncodedStreamInfo video = Assert.Single(indexed.Streams, stream => stream.Kind == MediaKind.Video);
            EncodedStreamInfo audio = Assert.Single(indexed.Streams, stream => stream.Kind == MediaKind.Audio);
            Assert.Equal(StreamFormats.Mpeg1Picture, video.Format);
            Assert.Equal(StreamFormats.Mp2, audio.Format);
            Assert.Equal(30, indexed.GetPacketCount(video.StreamIndex));
            Assert.Equal(30, indexed.GetPresentationUnitCount(video.StreamIndex));
            Assert.NotNull(reader.Info.IndexedDuration);
            using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            using MediaPacket audioTail = await indexed.ReadPacketAtAsync(audio.StreamIndex, indexed.GetPacketCount(audio.StreamIndex) - 1);
            Assert.Equal(Mp2FrameHeader.Read(audioTail.Data.Span).FrameBytes, audioTail.Data.Length);
            source.Reads.Clear();
            using MediaPacket second = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            long expectedIndex = second.StreamIndex == first.StreamIndex ? 1 : 0;
            using MediaPacket same = await indexed.ReadPacketAtAsync(second.StreamIndex, expectedIndex);
            Assert.Equal(second.PresentationTime, same.PresentationTime);
            Assert.Equal(second.Data.ToArray(), same.Data.ToArray());
            Assert.Equal(second.Data.Length * 2, source.Reads.Sum(read => read.Length));
        }

        [Fact]
        public async Task CompletingCompletePictureInputKeepsBothQueuedAndFinalReferences()
        {
            byte[] program = await File.ReadAllBytesAsync(Path.Combine(Data, "Mpeg1Video", "ipb.mpg"));
            await using TrackingRandomAccessSource source = new(program);
            MediaBufferAllocator allocator = new(1 << 20);
            await using IContainerReader reader = await new MpegPsReaderFactory().OpenAsync(source, allocator);
            IIndexedContainerReader indexed = Assert.IsAssignableFrom<IIndexedContainerReader>(reader);
            EncodedStreamInfo stream = Assert.Single(reader.Streams, candidate => candidate.Kind == MediaKind.Video);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new Mpeg1DecoderFactory().Create(stream, allocator);
            using MediaPacket first = await indexed.ReadPacketAtAsync(stream.StreamIndex, 0);
            using MediaPacket second = await indexed.ReadPacketAtAsync(stream.StreamIndex, 1);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(first));
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(second));
            decoder.CompleteInput();
            using VideoFrame queued = decoder.Receive().Value;
            using VideoFrame final = decoder.Receive().Value;
            Assert.Equal(first.PresentationTime, queued.Timestamp);
            Assert.Equal(second.PresentationTime, final.Timestamp);
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
        }

        [Fact]
        public async Task OpenGopVideoSeeksMatchSequentialPlaybackIncludingLeadingBPictures()
        {
            byte[] program = await File.ReadAllBytesAsync(Path.Combine(Data, "Mpeg1Video", "ipb.mpg"));
            await using TrackingRandomAccessSource source = new(program);
            await using VideoSession video = await CreateEngine().OpenVideoAsync(source);
            Assert.True(video.CanSeek);
            List<(MediaTimestamp Time, byte[] Hash)> frames = [];
            while (await video.ReadFrameAsync() is VideoFrame frame)
            {
                using (frame)
                {
                    frames.Add((Assert.IsType<MediaTimestamp>(frame.Timestamp), SHA256.HashData(frame.Data.Span)));
                }
            }
            Assert.Equal(30, frames.Count);
            foreach (int index in new[] { 27, 10, 12, 22, 25, 0, 14, 29 })
            {
                (MediaTimestamp time, byte[] hash) = frames[index];
                source.Reads.Clear();
                await video.SeekAsync(time);
                using VideoFrame result = Assert.IsType<VideoFrame>(await video.ReadFrameAtOrAfterAsync(time));
                Assert.Equal(time, result.Timestamp);
                Assert.Equal(hash, SHA256.HashData(result.Data.Span));
                Assert.True(source.Reads.Sum(read => read.Length) < program.Length / 2);
            }
        }

        [Fact]
        public async Task AudioSeekPrerollsThePrecedingFrameAcrossPesBoundaries()
        {
            byte[] program = await File.ReadAllBytesAsync(Path.Combine(Data, "Mpeg1Video", "ipb.mpg"));
            await using TrackingRandomAccessSource source = new(program);
            await using AudioSession audio = await CreateEngine().OpenAudioAsync(source);
            Assert.True(audio.CanSeek);
            List<(MediaTimestamp Time, byte[] Hash)> frames = [];
            while (await audio.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    frames.Add((Assert.IsType<MediaTimestamp>(frame.Timestamp), SHA256.HashData(frame.GetPlane(0).Span)));
                }
            }
            Assert.True(frames.Count > 40);
            foreach (int index in new[] { 35, 1, 40, 0 })
            {
                (MediaTimestamp time, byte[] hash) = frames[index];
                source.Reads.Clear();
                await audio.SeekAsync(time);
                using AudioFrame result = Assert.IsType<AudioFrame>(await audio.ReadFrameAsync());
                Assert.Equal(time, result.Timestamp);
                Assert.Equal(hash, SHA256.HashData(result.GetPlane(0).Span));
                Assert.InRange(source.Reads.Sum(read => read.Length), 1, 2 * Mp2FrameHeader.MaximumIndexedFrameBytes);
            }
        }

        [Fact]
        public async Task SelectingVideoLeavesAnUnrelatedDamagedAudioTrackOpaque()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(Data, "Mpeg1Video", "ipb.mpg"));
            MediaBufferAllocator allocator = new(1 << 20);
            await using (TrackingRandomAccessSource original = new(bytes))
            await using (IContainerReader reader = await new MpegPsReaderFactory().OpenAsync(original, allocator))
            {
                IIndexedContainerReader indexed = Assert.IsAssignableFrom<IIndexedContainerReader>(reader);
                EncodedStreamInfo audio = Assert.Single(reader.Streams, stream => stream.Kind == MediaKind.Audio);
                using MediaPacket packet = await indexed.ReadPacketAtAsync(audio.StreamIndex, 7);
                int offset = bytes.AsSpan().IndexOf(packet.Data.Span[..16]);
                Assert.True(offset > 0);
                bytes[offset] ^= 0x80;
            }
            MediaEngine engine = CreateEngine();
            await using TrackingRandomAccessSource input = new(bytes);
            await using (VideoSession video = await engine.OpenVideoAsync(input))
            {
                using VideoFrame first = Assert.IsType<VideoFrame>(await video.ReadFrameAsync());
                Assert.Equal((64, 48), (first.Format.Width, first.Format.Height));
            }
            await Assert.ThrowsAsync<InvalidDataException>(() => engine.OpenAudioAsync(input).AsTask());
        }

        [Fact]
        public async Task PacketizedFieldPairsUseDisplayCadenceRatherThanCountingCodedPictures()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Data, "ReadSupport", "mpeg2-field-pairs.m2v"));
            byte[] program = PacketizeWithoutTimestamps(input);
            await using TrackingRandomAccessSource source = new(program, maxRead: 11);
            MediaBufferAllocator allocator = new(1 << 20);
            await using IContainerReader reader = await new MpegPsReaderFactory().OpenAsync(source, allocator);
            IIndexedVideoPresentationReader indexed = Assert.IsAssignableFrom<IIndexedVideoPresentationReader>(reader);
            Assert.Equal(5, indexed.GetPacketCount(0));
            Assert.Equal(3, indexed.GetPresentationUnitCount(0));
            Assert.Equal(new MediaTimestamp(7, new(1, 50)), AsTimestamp(reader.Info.IndexedDuration));
            ContainerVideoPresentationUnit final = indexed.GetPresentationUnit(0, 2);
            Assert.Equal(new MediaTimestamp(2, new(1, 25)), final.PresentationTime);
            Assert.Equal(new MediaDuration(3, new(1, 50)), final.Duration);
            await using VideoSession video = await CreateEngine().OpenVideoAsync(source);
            for (int i = 0; i < 3; i++)
            {
                ContainerVideoPresentationUnit unit = indexed.GetPresentationUnit(0, i);
                using VideoFrame frame = Assert.IsType<VideoFrame>(await video.ReadFrameAsync());
                Assert.Equal(unit.PresentationTime, frame.Timestamp);
                Assert.Equal(AsTimestamp(unit.Duration), AsTimestamp(frame.Duration));
            }
            Assert.Null(await video.ReadFrameAsync());
        }

        [Theory]
        [InlineData(31)]
        [InlineData(4093)]
        [InlineData(65534)]
        [InlineData(0)]
        public async Task ProgramIndexReadsEachByteOnlyOnceAcrossWindowAndPacketBoundaries(int fragmentSize)
        {
            byte[] pictures = await File.ReadAllBytesAsync(Path.Combine(Data, "Mpeg1Video", "ipb.m1v"));
            byte[] input = Enumerable.Repeat(pictures, 20).SelectMany(block => block).ToArray();
            byte[] program = PacketizeWithoutTimestamps(input, fragmentSize);
            await using TrackingRandomAccessSource source = new(program, maxRead: 1009);
            MediaBufferAllocator allocator = new(1 << 20);
            await using IContainerReader reader = await new MpegPsReaderFactory().OpenAsync(source, allocator);
            IIndexedContainerReader indexed = Assert.IsAssignableFrom<IIndexedContainerReader>(reader);
            Assert.Equal(600, indexed.GetPacketCount(0));
            long cursor = 0;
            foreach ((long offset, int length) in source.Reads)
            {
                Assert.Equal(cursor, offset);
                cursor += length;
            }
            Assert.Equal(program.Length, cursor);
            Assert.Equal(0, allocator.AllocatedBytes);
            using MemoryStream payload = new();
            for (int i = 0; i < 600; i++)
            {
                using MediaPacket packet = await indexed.ReadPacketAtAsync(0, i);
                payload.Write(packet.Data.Span);
            }
            Assert.Equal(input, payload.ToArray());
        }

        [Fact]
        public async Task MaximumLayerTwoFramesCanStraddlePesPacketsAndAnIncompleteTailFailsCleanly()
        {
            byte[] frame = new byte[Mp2FrameHeader.MaximumIndexedFrameBytes];
            new byte[] { 0xff, 0xfd, 0xea, 0xc0 }.CopyTo(frame, 0);
            Assert.Equal(frame.Length, Mp2FrameHeader.Read(frame).FrameBytes);
            byte[] bytes = Enumerable.Repeat(frame, 41).SelectMany(data => data).ToArray();
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(PacketizeWithoutTimestamps(bytes, 337, 0xc0));
            await using IContainerReader reader = await new MpegPsReaderFactory().OpenAsync(source, allocator);
            IIndexedContainerReader indexed = Assert.IsAssignableFrom<IIndexedContainerReader>(reader);
            Assert.Equal(41, indexed.GetPacketCount(0));
            using (MediaPacket tail = await indexed.ReadPacketAtAsync(0, 40))
            {
                Assert.Equal(frame, tail.Data.ToArray());
            }
            await using TrackingRandomAccessSource broken = new(PacketizeWithoutTimestamps(bytes.AsSpan(0, bytes.Length - 1), 337, 0xc0));
            await Assert.ThrowsAsync<InvalidDataException>(() => new MpegPsReaderFactory().OpenAsync(broken, allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static MediaTimestamp AsTimestamp(MediaDuration? duration)
        {
            MediaDuration value = Assert.IsType<MediaDuration>(duration);
            return new(value.Value, value.TimeBase);
        }

        private static byte[] PacketizeWithoutTimestamps(ReadOnlySpan<byte> input, int fragmentSize = 31, byte streamId = 0xe0)
        {
            using MemoryStream program = new();
            program.Write([0, 0, 1, 0xba, 0x21, 0, 1, 0, 1, 0x80, 0x0d, 0xd3]);
            Span<byte> header = stackalloc byte[] { 0, 0, 1, streamId, 0, 0, 0x0f };
            while (!input.IsEmpty)
            {
                int take = fragmentSize == 0 ? input.Length : Math.Min(input.Length, fragmentSize);
                if (fragmentSize != 0) { BinaryPrimitives.WriteUInt16BigEndian(header[4..6], (ushort)(take + 1)); }
                program.Write(header);
                program.Write(input[..take]);
                input = input[take..];
            }
            program.Write([0, 0, 1, 0xb9]);
            return program.ToArray();
        }

        private static MediaEngine CreateEngine() => new MediaEngineBuilder()
            .AddContainer(new MpegPsReaderFactory())
            .AddVideoDecoder(new Mpeg1DecoderFactory())
            .AddVideoDecoder(new Mpeg2DecoderFactory())
            .AddAudioDecoder(new Mp2DecoderFactory())
            .Build();
    }
}
