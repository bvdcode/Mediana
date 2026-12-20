// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;
using static Mediana.Tests.PlaybackTestData;

namespace Mediana.Tests
{
    public class BufferedProgramTests
    {
        private static Task<byte[]> ReadProgramAsync() =>
            File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video", "ipb.mpg"));

        [Theory]
        [InlineData(8192)]
        [InlineData(8193)]
        [InlineData(8195)]
        [InlineData(8196)]
        [InlineData(8203)]
        [InlineData(8209)]
        [InlineData(10239)]
        [InlineData(12280)]
        [InlineData(16383)]
        [InlineData(28669)]
        public async Task IndexOnlyAdvertisesStablePicturesAndWholeAudioFrames(int split)
        {
            byte[] bytes = await ReadProgramAsync();
            await using AppendableByteSource source = new();
            source.Append(bytes.AsSpan(0, split));
            await using IRandomAccessByteSource prefix = source.OpenSnapshot();
            source.Append(bytes.AsSpan(split));
            source.Complete();
            await using IRandomAccessByteSource full = source.OpenSnapshot();
            await CompareIndexAsync(prefix, full);
            Assert.Equal(0, source.Position);
        }

        [Theory]
        [InlineData(8210)]
        [InlineData(10240)]
        [InlineData(10244)]
        [InlineData(12288)]
        public async Task UnboundedVideoWaitsForTheNextSystemPacket(int split)
        {
            byte[] bytes = await ReadProgramAsync();
            const int thirdVideoPacket = 8204;
            bytes.AsSpan(thirdVideoPacket + 4, 2).Clear();
            await using AppendableByteSource source = new();
            source.Append(bytes.AsSpan(0, split));
            await using IRandomAccessByteSource prefix = source.OpenSnapshot();
            await using TrackingRandomAccessSource full = new(bytes);
            await CompareIndexAsync(prefix, full);
        }

        private static async Task CompareIndexAsync(IRandomAccessByteSource prefix, IRandomAccessByteSource full)
        {
            MediaBufferAllocator allocator = new(1 << 20);
            MpegPsReaderFactory factory = new();
            await using IContainerReader original = await factory.OpenAsync(full, allocator);
            await using IContainerReader buffered = await factory.OpenAsync(prefix, allocator);
            IIndexedContainerReader reference = Assert.IsAssignableFrom<IIndexedContainerReader>(original);
            IIndexedContainerReader indexed = Assert.IsAssignableFrom<IIndexedContainerReader>(buffered);
            Assert.Equal(2, indexed.Streams.Count);
            foreach (EncodedStreamInfo stream in indexed.Streams)
            {
                int id = stream.StreamIndex;
                long count = indexed.GetPacketCount(id);
                Assert.InRange(count, 1, reference.GetPacketCount(id));
                long bytes = 0;
                for (long i = 0; i < count; i++)
                {
                    using MediaPacket expected = await reference.ReadPacketAtAsync(id, i);
                    using MediaPacket actual = await indexed.ReadPacketAtAsync(id, i);
                    Assert.Equal(expected.PresentationTime, actual.PresentationTime);
                    Assert.Equal(expected.DecodeTime, actual.DecodeTime);
                    Assert.Equal(expected.Data.Span, actual.Data.Span);
                    bytes += actual.Data.Length;
                }
                Assert.Equal(bytes, buffered.Info.StreamInfo![id].PacketIndex!.PayloadBytes);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(PlaybackFrameSelection.AtOrAfter)]
        [InlineData(PlaybackFrameSelection.PreviousRandomAccess)]
        public async Task SeeksRetainPictureOrderAndSampleAccurateAudioWhileDataArrives(PlaybackFrameSelection selection)
        {
            byte[] bytes = await ReadProgramAsync();
            await using AppendableByteSource source = new();
            int split = bytes.Length * 3 / 4;
            source.Append(bytes.AsSpan(0, split));
            await using IRandomAccessByteSource prefix = source.OpenSnapshot();
            await using PlaybackSession buffered = await Engine.OpenPlaybackAsync(prefix);
            await using TrackingRandomAccessSource original = new(bytes);
            await using PlaybackSession reference = await Engine.OpenPlaybackAsync(original);
            Assert.True(buffered.CanSeek);
            foreach (int ms in new[] { 90, 510, 30, 405 })
            {
                TimeSpan time = TimeSpan.FromMilliseconds(ms);
                using VideoFrame? expected = await reference.SeekFrameAsync(time, selection);
                using VideoFrame? actual = await buffered.SeekFrameAsync(time, selection);
                Assert.NotNull(expected);
                Assert.NotNull(actual);
                Assert.Equal(expected.Timestamp, actual.Timestamp);
                Assert.Equal(expected.Data.Span, actual.Data.Span);
                Assert.Equal(await ReadAudioAsync(reference), await ReadAudioAsync(buffered));
                await reference.SeekAsync(time);
                await buffered.SeekAsync(time);
                Assert.Equal(await ReadAudioAsync(reference), await ReadAudioAsync(buffered));
            }
            source.Append(bytes.AsSpan(split));
            source.Complete();
            Assert.Equal(0, source.Position);
            await using IRandomAccessByteSource completed = source.OpenSnapshot();
            await using PlaybackSession ready = await Engine.OpenPlaybackAsync(completed);
            using VideoFrame? tail = await ready.SeekFrameAsync(TimeSpan.FromMilliseconds(1160));
            Assert.NotNull(tail);
            using VideoFrame? past = await buffered.SeekFrameAsync(TimeSpan.FromMilliseconds(1160));
            Assert.Null(past);
        }

        private static async Task<byte[]> ReadAudioAsync(PlaybackSession player)
        {
            using MemoryStream pcm = new();
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(65), (frame, _) =>
            {
                if (frame.Audio is AudioFrame audio) { pcm.Write(audio.GetPlane(0).Span); }
                return ValueTask.CompletedTask;
            });
            Assert.NotEqual(0, pcm.Length);
            return pcm.ToArray();
        }

        [Fact]
        public async Task IncompleteTailIsAllowedOnlyDuringDownloadAndInvalidPacketsStillFail()
        {
            byte[] bytes = await ReadProgramAsync();
            MediaBufferAllocator allocator = new(1 << 20);
            MpegPsReaderFactory factory = new();
            await using AppendableByteSource source = new();
            source.Append(bytes.AsSpan(0, 15));
            await using IRandomAccessByteSource opening = source.OpenSnapshot();
            await Assert.ThrowsAsync<EndOfStreamException>(() => factory.OpenAsync(opening, allocator).AsTask());
            source.Append(bytes.AsSpan(15, 8196 - 15));
            source.Complete();
            await using IRandomAccessByteSource truncated = source.OpenSnapshot();
            await Assert.ThrowsAsync<InvalidDataException>(() => factory.OpenAsync(truncated, allocator).AsTask());
            await using AppendableByteSource bad = new();
            bytes[8192] = 1;
            bad.Append(bytes.AsSpan(0, 12288));
            await using IRandomAccessByteSource corrupt = bad.OpenSnapshot();
            await Assert.ThrowsAsync<InvalidDataException>(() => factory.OpenAsync(corrupt, allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
