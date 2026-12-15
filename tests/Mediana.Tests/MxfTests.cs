// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Mediana.Codecs.H264;
using Mediana.Codecs.Mpeg2;
using Mediana.Codecs.Pcm;
using Mediana.Containers;
using Mediana.Containers.Mxf;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana.Tests
{
    public class MxfTests
    {
        private static readonly TimeBase Clock = new(1, 25);
        private static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "Data", "Mxf", name);
        private static MediaEngine Engine() => new MediaEngineBuilder()
            .AddContainer(new MxfReaderFactory())
            .AddVideoDecoder(new H264AnnexBDecoderFactory())
            .AddVideoDecoder(new Mpeg2DecoderFactory())
            .AddAudioDecoder(new PcmDecoderFactory())
            .Build();

        [Fact]
        public async Task ProbeExposesTheMaterialTracksAndTheirIndependentClocks()
        {
            await using RandomAccessStreamByteSource source = new(File.OpenRead(PathOf("av.mxf")));
            MediaInfo info = await Engine().ProbeAsync(source);
            Assert.Equal("mxf", info.Container?.FormatId);
            Assert.Equal(new MediaDuration(25, Clock), info.Duration);
            Assert.Equal(["h264", "pcm"], info.Streams.Select(stream => stream.CodecId));
            Assert.Equal(Clock, info.Streams[0].TimeBase);
            Assert.Equal(new TimeBase(1, 48000), info.Streams[1].TimeBase);
            VideoStreamConfiguration video = Assert.Single(Assert.IsType<VideoStreamMetadata>(info.StreamMetadata[0]).Configurations);
            Assert.Equal((96, 64), (video.Width, video.Height));
            AudioStreamMetadata pcm = Assert.IsType<AudioStreamMetadata>(info.StreamMetadata[1]);
            Assert.Equal((48000, 1, 16), (pcm.SampleRate, pcm.ChannelCount, pcm.BitsPerSample));
        }

        [Theory]
        [InlineData("av.mxf", 0, 25, "6E0FBADE0FB8BBBA100AC420111847AA523F0FFAC76AC46E5A0B8771CFE2C477")]
        [InlineData("av.mxf", 1, 25, "9DA3FC15E74CF855A9E9CD349B5689FE2A2AB2BBD8666A3906B31390A183F07E")]
        [InlineData("mpeg.mxf", 0, 25, "6DDF46E88439DA5376C65656289B7A7A8A51DFFE581413F00943AA358D3D638D")]
        [InlineData("pcm.mxf", 0, 3, "5D1E4CE9A26BBB6CF1345AB383FDCC2083007CC713516D95E8C60215CE98D4A6")]
        public async Task IndexedAndSequentialPayloadsMatchIndependentDemuxing(string name, int stream, int count, string expected)
        {
            await using TrackingRandomAccessSource source = new(await File.ReadAllBytesAsync(PathOf(name)));
            MediaBufferAllocator allocator = new(1 << 20);
            await using (IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, allocator))
            {
                IIndexedPacketRangeReader ranges = Assert.IsAssignableFrom<IIndexedPacketRangeReader>(reader);
                Assert.Equal(count, ranges.GetPacketCount(stream));
                int reads = source.Reads.Count;
                int? size = await ranges.GetPacketSizeAsync(stream, count - 1);
                Assert.Equal(reads, source.Reads.Count);
                byte[] end = new byte[19];
                int offset = size!.Value - 11;
                Assert.Equal(11, await ranges.ReadPacketRangeAtAsync(stream, count - 1, offset, end));
                Assert.Equal(11, source.Reads[^1].Length);
                using MediaPacket last = await ranges.ReadPacketAtAsync(stream, count - 1);
                Assert.True(last.Data.Span[offset..].SequenceEqual(end.AsSpan(0, 11)));
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                int packets = 0;
                while (await reader.ReadPacketAsync() is { } packet)
                {
                    using (packet)
                    {
                        if (packet.StreamIndex != stream) { continue; }
                        hash.AppendData(packet.Data.Span);
                        if (reader.Streams[stream].Kind == MediaKind.Audio)
                        {
                            Assert.Equal(1920L * packets, packet.PresentationTime?.Value);
                            Assert.Equal(1920, packet.Duration?.Value);
                        }
                        packets++;
                    }
                }
                Assert.Equal(count, packets);
                Assert.Equal(expected, Convert.ToHexString(hash.GetHashAndReset()));
            }
            Assert.False(source.IsDisposed);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("av.mxf", "1B89EC41B17C78F51F337F0F23F14DD408E9E0F3DFA6B1445028CA14BCBEB015")]
        [InlineData("mpeg.mxf", null)]
        public async Task ReorderedPicturesDecodeAndSeekInDisplayOrder(string name, string? reference)
        {
            await using RandomAccessStreamByteSource source = new(File.OpenRead(PathOf(name)));
            MediaEngine engine = Engine();
            byte[] target = [];
            byte[]? samples = reference is null ? await InflateAsync("mpeg.yuv.gz") : null;
            int maximumError = 0;
            await using (VideoSession session = await engine.OpenVideoAsync(source))
            {
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                for (int i = 0; i < 25; i++)
                {
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                    Assert.Equal(new MediaTimestamp(i, Clock), frame.Timestamp);
                    byte[] data = Pixels(frame);
                    hash.AppendData(data);
                    if (samples is not null)
                    {
                        for (int pixel = 0; pixel < data.Length; pixel++)
                        {
                            int error = Math.Abs(samples[i * data.Length + pixel] - data[pixel]);
                            maximumError = Math.Max(maximumError, error);
                        }
                    }
                    if (i == 14) { target = data; }
                }
                Assert.Null(await session.ReadFrameAsync());
                if (reference is not null) { Assert.Equal(reference, Convert.ToHexString(hash.GetHashAndReset())); }
                Assert.InRange(maximumError, 0, 3);
            }
            await using VideoSession seek = await engine.OpenVideoAsync(source);
            MediaTimestamp time = new(14, Clock);
            using VideoFrame selected = Assert.IsType<VideoFrame>(await seek.ReadFrameAtOrAfterAsync(time));
            Assert.Equal(time, selected.Timestamp);
            Assert.Equal(target, Pixels(selected));
        }

        [Theory]
        [InlineData("av.mxf", 1, 48000, "9DA3FC15E74CF855A9E9CD349B5689FE2A2AB2BBD8666A3906B31390A183F07E")]
        [InlineData("pcm.mxf", 0, 5760, "2A2140566235B45A30E93876CD635EB357C82C10F90C1A90E6EE0EDFF1E3BCA7")]
        [InlineData("tc.mxf", 1, 4805, "1AF672D12ACF0A580933BE4EBEA8D827E86326114C5895F743E372A583AE0F60")]
        public async Task PcmDecoderPreservesEverySampleAndClock(string name, int stream, long count, string expected)
        {
            await using RandomAccessStreamByteSource source = new(File.OpenRead(PathOf(name)));
            await using AudioSession session = await Engine().OpenAudioAsync(source, stream);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long position = 0;
            while (await session.ReadFrameAsync() is { } frame)
            {
                using (frame)
                {
                    Assert.Equal(new MediaTimestamp(position, new(1, 48000)), frame.Timestamp);
                    position += frame.SamplesPerChannel;
                    byte[] bytes = frame.GetPlane(0).ToArray();
                    if (!BitConverter.IsLittleEndian)
                    {
                        int width = frame.Format.BytesPerSample;
                        for (int i = 0; i < bytes.Length; i += width) { Array.Reverse(bytes, i, width); }
                    }
                    hash.AppendData(bytes);
                }
            }
            Assert.Equal(count, position);
            Assert.Equal(expected, Convert.ToHexString(hash.GetHashAndReset()));
        }

        [Fact]
        public async Task OpeningAvcReadsOnlyTheSlicePrefixInsidePredictivePictures()
        {
            byte[] data = await File.ReadAllBytesAsync(PathOf("av.mxf"));
            await using TrackingRandomAccessSource source = new(data);
            await using IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, new(1 << 20));
            IIndexedPacketRangeReader packets = Assert.IsAssignableFrom<IIndexedPacketRangeReader>(reader);
            int openingReads = source.Reads.Count;
            byte[] prefix = new byte[5];
            Assert.Equal(5, await packets.ReadPacketPrefixAtAsync(0, 1, prefix));
            Assert.Equal(new byte[] { 0, 0, 0, 1, 0x41 }, prefix);
            long start = source.Reads[^1].Offset;
            const int KlvHeaderBytes = 20;
            (long offset, int bytes) = Assert.Single(source.Reads.Take(openingReads),
                read => read.Offset < start + prefix.Length && read.Offset + read.Length > start - KlvHeaderBytes);
            Assert.Equal(start - KlvHeaderBytes, offset);
            Assert.True(bytes >= KlvHeaderBytes + prefix.Length);
            int length = Assert.IsType<int>(await packets.GetPacketSizeAsync(0, 1));
            Assert.DoesNotContain(source.Reads.Take(openingReads),
                read => read.Offset < start + length && read.Offset + read.Length > start + length / 2);
        }

        [Fact]
        public async Task OpeningClipCoalescesMetadataAndSkipsPictureData()
        {
            byte[] data = await File.ReadAllBytesAsync(PathOf("mpeg.mxf"));
            await using TrackingRandomAccessSource source = new(data);
            await using IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, new(1 << 20));
            int picture = data.AsSpan().IndexOf(Convert.FromHexString("000001B3"));
            Assert.True(picture > 0);
            const int PayloadBytes = 32321;
            Assert.DoesNotContain(source.Reads, read => read.Offset + read.Length > picture && read.Offset < picture + PayloadBytes);
            Assert.InRange(source.Reads.Count, 1, 24);
            Assert.Equal(25, Assert.IsAssignableFrom<IIndexedContainerReader>(reader).GetPacketCount(0));
        }

        [Theory]
        [InlineData(0x80)]
        [InlineData(0x89)]
        [InlineData(0xff)]
        public async Task RejectsIndefiniteAndOversizedBerLengths(int firstOctet)
        {
            byte[] data = await File.ReadAllBytesAsync(PathOf("pcm.mxf"));
            data[16] = (byte)firstOctet;
            await using TrackingRandomAccessSource source = new(data, 1);
            MediaBufferAllocator allocator = new(1 << 20);
            await Assert.ThrowsAsync<InvalidDataException>(() => new MxfReaderFactory().OpenAsync(source, allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task RejectsInconsistentTemporalMapAndReleasesIndexPages()
        {
            byte[] data = await File.ReadAllBytesAsync(PathOf("mpeg.mxf"));
            int array = data.AsSpan().LastIndexOf(Convert.FromHexString("3F0A017F000000190000000F"));
            Assert.True(array > 0);
            data[array + 12] = 0x7f;
            await using TrackingRandomAccessSource source = new(data, 5);
            MediaBufferAllocator allocator = new(1 << 20);
            await Assert.ThrowsAsync<InvalidDataException>(() => new MxfReaderFactory().OpenAsync(source, allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task FailedAllocationAndCancellationReleaseOpeningState()
        {
            await using TrackingRandomAccessSource source = new(await File.ReadAllBytesAsync(PathOf("av.mxf")));
            MxfReaderFactory factory = new();
            MediaBufferAllocator budget = new(4096);
            await Assert.ThrowsAsync<MediaMemoryLimitException>(() => factory.OpenAsync(source, budget).AsTask());
            Assert.Equal(0, budget.AllocatedBytes);
            using CancellationTokenSource cancellation = new();
            source.AfterRead = cancellation.Cancel;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => factory.OpenAsync(source, budget, cancellation.Token).AsTask());
            Assert.Equal(0, budget.AllocatedBytes);
        }

        [Fact]
        public async Task DropFrameTimecodeDoesNotRoundTheSoundSampleClock()
        {
            await using TrackingRandomAccessSource source = new(await File.ReadAllBytesAsync(PathOf("tc.mxf")));
            await using IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, new(1 << 20));
            Assert.Equal("01:01:00;02", Assert.Single(Assert.Single(reader.Info.Tags!, tag => tag.Name == "timecode").Values));
            Assert.Equal(new TimeBase(1001, 30000), reader.Streams[0].TimeBase);
            IIndexedPacketTimingReader index = Assert.IsAssignableFrom<IIndexedPacketTimingReader>(reader);
            int reads = source.Reads.Count;
            TimeBase pcm = new(1, 48000);
            Assert.Equal(new MediaDuration(1602, pcm), index.GetPacketTiming(1, 0).Duration);
            Assert.Equal(new MediaDuration(1601, pcm), index.GetPacketTiming(1, 1).Duration);
            Assert.Equal(new MediaTimestamp(3203, pcm), index.GetPacketTiming(1, 2).PresentationTime);
            Assert.Equal(new MediaDuration(1602, pcm), index.GetPacketTiming(1, 2).Duration);
            Assert.Equal(1, index.FindSeekPoint(1, new(3202, pcm), 3)?.PacketIndex);
            Assert.Equal(reads, source.Reads.Count);
        }

        [Fact]
        public async Task LinkedBodyPartitionsUseStreamOffsetsAcrossSuccessiveIndexes()
        {
            byte[] data = await InflateAsync("parts.mxf.gz");
            await using TrackingRandomAccessSource source = new(data);
            MediaBufferAllocator allocator = new(1 << 20);
            await using (IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, allocator))
            {
                IIndexedPacketTimingReader index = Assert.IsAssignableFrom<IIndexedPacketTimingReader>(reader);
                Assert.Equal(575, index.GetPacketCount(0));
                Assert.InRange(source.Reads.Count, 1, 1250);
                byte[] systemKey = Convert.FromHexString("060E2B34020501010D01030104010100");
                Assert.Equal(3, source.Reads.Count(read =>
                    read.Length >= systemKey.Length && data.AsSpan((int)read.Offset, systemKey.Length).SequenceEqual(systemKey)));
                foreach (int first in new[] { 0, 275, 550 })
                {
                    Assert.Equal(first, index.FindSeekPoint(0, new(first, Clock), 575)?.PacketIndex);
                    Assert.True(index.GetPacketTiming(0, first).IsKeyFrame);
                }
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                while (await reader.ReadPacketAsync() is { } packet)
                {
                    using (packet) { hash.AppendData(packet.Data.Span); }
                }
                Assert.Equal("6C11AD3F2D324F6AADEF94E41E3EF71D047CEB93072AF974D280D9F295DD4968",
                    Convert.ToHexString(hash.GetHashAndReset()));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(6, true)]
        [InlineData(5, false)]
        public async Task ConstantSizeIndexUsesOnlyCompleteBodyCoverage(int duration, bool indexed)
        {
            byte[] data = await InflateAsync("d10.mxf.gz");
            int field = data.AsSpan().IndexOf(Convert.FromHexString("3F0D000800000000000000003F05000400034000"));
            Assert.True(field > 0);
            BinaryPrimitives.WriteInt64BigEndian(data.AsSpan(field + 4), duration);
            byte[] systemKey = Convert.FromHexString("060E2B34020501010D01030104010100");
            int last = data.AsSpan().LastIndexOf(systemKey);
            Assert.True(last > field);
            await using TrackingRandomAccessSource source = new(data);
            MediaBufferAllocator allocator = new(1 << 20);
            await using (IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, allocator))
            {
                IIndexedPacketRangeReader ranges = Assert.IsAssignableFrom<IIndexedPacketRangeReader>(reader);
                Assert.Equal(6, ranges.GetPacketCount(0));
                Assert.Equal(6, ranges.GetPacketCount(1));
                Assert.Equal(!indexed, source.Reads.Any(read => read.Offset == last));
                using MediaPacket sound = await ranges.ReadPacketAtAsync(1, 5);
                Assert.Equal("FC8106B8031E2BA1B6B20197A78A9C4059B6681E1DA9C8C577EDB09C629F9335",
                    Convert.ToHexString(SHA256.HashData(sound.Data.Span)));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task D10SoundExposesSelectedChannelsAndUnalignedRangesAsPcm()
        {
            await using TrackingRandomAccessSource source = new(await InflateAsync("d10.mxf.gz"));
            await using IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, new(1 << 20));
            IIndexedPacketRangeReader ranges = Assert.IsAssignableFrom<IIndexedPacketRangeReader>(reader);
            Assert.Equal(7680, await ranges.GetPacketSizeAsync(1, 0));
            using MediaPacket packet = await ranges.ReadPacketAtAsync(1, 0);
            Assert.Equal("2ADF7296617E400714FF53FB064EED29108A62C734F938B148D50D0606F877C3",
                Convert.ToHexString(SHA256.HashData(packet.Data.Span)));
            byte[] bytes = new byte[17];
            Assert.Equal(17, await ranges.ReadPacketRangeAtAsync(1, 0, 27, bytes));
            Assert.True(packet.Data.Span.Slice(27, 17).SequenceEqual(bytes));
        }

        [Fact]
        public async Task MonoPairPreservesLeftRightSampleOrderAcrossSeekAndTrackSwitches()
        {
            await using TrackingRandomAccessSource source = new(await InflateAsync("pair.mxf.gz"));
            await using PlaybackSession player = await Engine().OpenPlaybackAsync(source, new() { RightAudioStreamIndex = 2 });
            Assert.Equal(1, player.AudioStream!.StreamIndex);
            Assert.Equal(2, player.RightAudioStream!.StreamIndex);
            int pictures = 0;
            int sample = 0;
            bool swapped = false;
            await player.AdvanceAsync(TimeSpan.FromSeconds(1), Check);
            Assert.Equal(7680, sample);
            Assert.Equal(4, pictures);
            Assert.True(player.HasEnded);
            Assert.Equal(TimeSpan.FromMilliseconds(160), player.Duration);
            await player.SeekAsync(TimeSpan.FromTicks(250001));
            sample = 1201;
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(1), Check);
            Assert.Equal(1920, sample);
            await player.SelectStereoAudioAsync(2, 1);
            swapped = true;
            sample = 1249;
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(1), Check);
            Assert.Equal(1920, sample);
            await player.SelectAudioStreamAsync(2);
            Assert.Null(player.RightAudioStream);
            int mono = 0;
            await player.AdvanceAsync(TimeSpan.FromSeconds(1), (frame, _) =>
            {
                if (frame.Audio is AudioFrame audio)
                {
                    Assert.Single(audio.Format.Channels);
                    mono += audio.SamplesPerChannel;
                }
                return ValueTask.CompletedTask;
            });
            Assert.Equal(7680 - 1297, mono);
            await player.DisposeAsync();
            Assert.Equal(0, player.AllocatedBufferBytes);

            ValueTask Check(DecodedMediaFrame frame, CancellationToken token)
            {
                if (frame.Audio is not AudioFrame audio)
                {
                    pictures++;
                    return ValueTask.CompletedTask;
                }
                Assert.Equal(player.AudioStream!.StreamIndex, frame.StreamIndex);
                Assert.Equal(AudioSampleFormat.Float32, audio.Format.SampleFormat);
                Assert.Equal(AudioStorageLayout.Interleaved, audio.Format.Layout);
                Assert.Equal(["front-left", "front-right"], audio.Format.Channels);
                Assert.Equal(0, new MediaTimestamp(sample, new(1, 48000)).CompareTo(audio.Timestamp!.Value));
                ReadOnlySpan<float> values = MemoryMarshal.Cast<byte, float>(audio.GetPlane(0).Span);
                for (int index = 0; index < audio.SamplesPerChannel; index++, sample++)
                {
                    Assert.Equal((sample % 257 - 128) / 256f, values[index * 2 + (swapped ? 1 : 0)]);
                    Assert.Equal((126 - sample % 251) / 256f, values[index * 2 + (swapped ? 0 : 1)]);
                }
                return ValueTask.CompletedTask;
            }
        }

        private static async Task<byte[]> InflateAsync(string name)
        {
            await using FileStream file = File.OpenRead(PathOf(name));
            await using GZipStream compressed = new(file, CompressionMode.Decompress);
            using MemoryStream bytes = new();
            await compressed.CopyToAsync(bytes);
            return bytes.ToArray();
        }

        private static byte[] Pixels(VideoFrame frame)
        {
            using MemoryStream data = new();
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    data.Write(frame.GetRow(plane, row));
                }
            }
            return data.ToArray();
        }
    }
}
