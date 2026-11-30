// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;
using Mediana.Codecs.H264;
using Mediana.Codecs.Pcm;
using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Audio;

namespace Mediana.Tests
{
    public class Mp4SoundDescriptionTests
    {
        [Theory]
        [InlineData(48000)]
        [InlineData(96000)]
        [InlineData(44100)]
        public async Task Version2UsesExtendedDeclarationsAndDefinitiveCodecConfiguration(int declaredRate)
        {
            byte[] file = await Mp4TestData.ReadAsync("avc-sound-v2.mov");
            int payload = Mp4TestData.PayloadOffset(file, "mp4a");
            double rate = declaredRate;
            BinaryPrimitives.WriteInt64BigEndian(file.AsSpan(payload + 32), BitConverter.DoubleToInt64Bits(rate));
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(file, 7);
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator))
            {
                Mp4TrackInfo audio = Assert.Single(reader.Tracks, track => track.Stream.CodecId == "aac");
                Assert.Equal((int)rate, audio.DeclaredAudioSampleRate);
                Assert.Equal(1, audio.DeclaredAudioChannels);
                AacConfiguration? configuration = AacConfiguration.ReadAudioSpecificConfig(audio.Stream.Configuration.Span, out string? reason);
                Assert.Null(reason);
                Assert.NotNull(configuration);
                Assert.Equal(48000, configuration.SampleRate);
                Assert.Equal(1, configuration.ChannelCount);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(16, 0)]
        [InlineData(18, 0)]
        [InlineData(20, 0)]
        [InlineData(22, 1)]
        public async Task Version2ValidatesReservedLegacyConstants(int offset, ushort value)
        {
            byte[] file = await Mp4TestData.ReadAsync("avc-sound-v2.mov");
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(Mp4TestData.PayloadOffset(file, "mp4a") + offset), value);
            await RejectAsync<InvalidDataException>(file);
        }

        [Theory]
        [InlineData(28, 71)]
        [InlineData(28, 76)]
        [InlineData(48, 16)]
        [InlineData(52, 1)]
        [InlineData(56, 1)]
        [InlineData(40, 0)]
        [InlineData(40, uint.MaxValue)]
        public async Task UnsupportedVersion2StructuresFailWithoutRetainingStorage(int offset, uint value)
        {
            byte[] file = await Mp4TestData.ReadAsync("avc-sound-v2.mov");
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(Mp4TestData.PayloadOffset(file, "mp4a") + offset), value);
            await RejectAsync<NotSupportedException>(file);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-48000)]
        [InlineData(48000.5)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(2147483648d)]
        public async Task UnsupportedVersion2RatesAreExplicit(double rate)
        {
            byte[] file = await Mp4TestData.ReadAsync("avc-sound-v2.mov");
            BinaryPrimitives.WriteInt64BigEndian(file.AsSpan(Mp4TestData.PayloadOffset(file, "mp4a") + 32), BitConverter.DoubleToInt64Bits(rate));
            await RejectAsync<NotSupportedException>(file);
        }

        [Fact]
        public Task Complete96KhzAacWithZeroContainerRateMatchesIndependentPcm() =>
            HighRateAacTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Aac"));

        [Theory]
        [InlineData(0)]
        [InlineData(44100)]
        public async Task ContainerSampleRateDoesNotReplaceDefinitiveAacConfiguration(int declaredRate)
        {
            byte[] file = await Mp4TestData.ReadAsync("avc-aac.mp4");
            int payload = Mp4TestData.PayloadOffset(file, "mp4a");
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(payload + 24), (uint)declaredRate << 16);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(file, 7);
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator))
            {
                Mp4TrackInfo audio = Assert.Single(reader.Tracks, track => track.Stream.CodecId == "aac");
                Assert.Equal(declaredRate, audio.DeclaredAudioSampleRate);
                AacConfiguration? configuration = AacConfiguration.ReadAudioSpecificConfig(audio.Stream.Configuration.Span, out string? reason);
                Assert.Null(reason);
                Assert.NotNull(configuration);
                Assert.Equal(48000, configuration.SampleRate);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task CompleteQuickTimeAacMatchesIndependentTimingAndNoiseEnergy() =>
            await QuickTimeAacTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Metadata"));

        [Fact]
        public async Task RealQuickTimeAacReadsWaveConfigurationAndRedefinedPackets()
        {
            byte[] file = await ReadAsync();
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(file, 7);
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator))
            {
                Assert.Equal(3, reader.Tracks.Count);
                Assert.Equal("aac", reader.Tracks[1].Stream.CodecId);
                Assert.Equal(48000, reader.Tracks[1].DeclaredAudioSampleRate);
                Assert.True(reader.Tracks[1].SampleCount > 0);
                Assert.NotEmpty(reader.Tracks[1].Stream.Configuration.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(0xffff)]
        public async Task LegacyUncompressedSampleFictionIsNotTreatedAsCompressedPackets(int compressionId)
        {
            byte[] file = await ReadAsync();
            int payload = Mp4TestData.PayloadOffset(file, "mp4a");
            Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(payload + 8)));
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(payload + 20), (ushort)compressionId);
            await RejectAsync<NotSupportedException>(file);
        }

        [Fact]
        public async Task VariableRateUsesTheSampleTablesDespiteNonzeroPacketSizeHints()
        {
            byte[] original = await ReadAsync();
            byte[] modified = (byte[])original.Clone();
            Mp4TestData.SetUInt32(modified, "mp4a", 32, 11);
            Mp4TestData.SetUInt32(modified, "mp4a", 36, 777);
            await using TrackingRandomAccessSource originalSource = new(original);
            await using TrackingRandomAccessSource modifiedSource = new(modified);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using Mp4Reader expected = await Mp4Reader.OpenAsync(originalSource, allocator);
            await using Mp4Reader actual = await Mp4Reader.OpenAsync(modifiedSource, allocator);
            Mp4TrackInfo[] audioTracks = actual.Tracks.Where(track => track.Stream.CodecId == "aac").ToArray();
            Assert.Equal(2, audioTracks.Length);
            foreach (Mp4TrackInfo audio in audioTracks)
            {
                int stream = audio.Stream.StreamIndex;
                long count = actual.GetPacketCount(stream);
                Assert.Equal(expected.GetPacketCount(stream), count);
                for (int sample = 0; sample < count; sample++)
                {
                    Assert.Equal(expected.GetSampleInfo(stream, sample), actual.GetSampleInfo(stream, sample));
                    using MediaPacket expectedPacket = await expected.ReadPacketAtAsync(stream, sample);
                    using MediaPacket actualPacket = await actual.ReadPacketAtAsync(stream, sample);
                    Assert.True(expectedPacket.Data.Span.SequenceEqual(actualPacket.Data.Span));
                }
            }
        }

        [Fact]
        public async Task SowtMatchesIndependentDemuxAndPcmAndDoesNotBlockVideo()
        {
            byte[] file = await Mp4TestData.ReadAsync("avc-sowt.mov");
            TimeBase clock = new(1, 48000);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using (TrackingRandomAccessSource source = new(file))
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator,
                new Mp4ReadOptions { MaxSamplesPerTrack = 10 }))
            {
                Mp4TrackInfo audio = Assert.Single(reader.Tracks, track => track.SampleEntry == "sowt");
                Assert.Equal(48000, audio.DeclaredAudioSampleRate);
                Assert.Equal(2, audio.DeclaredAudioChannels);
                Assert.Equal(new MediaDuration(10080, clock), audio.MediaDuration);
                int stream = audio.Stream.StreamIndex;
                int[] offsets = [1168, 5264, 9360, 13456, 17563, 21659, 25755, 29851, 34003, 38099];
                Assert.Equal(offsets.Length, reader.GetPacketCount(stream));
                for (int sample = 0; sample < offsets.Length; sample++)
                {
                    int duration = Math.Min(1024, 10080 - sample * 1024);
                    MediaTimestamp timestamp = new(sample * 1024, clock);
                    Assert.Equal(new Mp4SampleInfo(stream, sample, offsets[sample], duration * 4,
                        timestamp, timestamp, new MediaDuration(duration, clock), true), reader.GetSampleInfo(stream, sample));
                }
                ContainerSeekPoint seek = Assert.IsType<ContainerSeekPoint>(reader.FindSeekPoint(stream, new(5000, clock), offsets.Length));
                Assert.Equal(4, seek.PacketIndex);
            }
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory())
                .AddAudioDecoder(new PcmDecoderFactory()).AddVideoDecoder(new H264DecoderFactory()).Build();
            await using TrackingRandomAccessSource media = new(file);
            await using (AudioSession audio = await engine.OpenAudioAsync(media))
            {
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                int samples = 0;
                while (await audio.ReadFrameAsync() is AudioFrame frame)
                {
                    using (frame)
                    {
                        Assert.Equal(new MediaTimestamp(samples, clock), frame.Timestamp);
                        hash.AppendData(frame.GetPlane(0).Span);
                        samples += frame.SamplesPerChannel;
                    }
                }
                Assert.Equal(10080, samples);
                Assert.Equal("e18fd6407505955943a2a0667028f840cb017d6a28ee33a9e3eb019d8767e0af", Convert.ToHexStringLower(hash.GetHashAndReset()));
            }
            await using VideoSession video = await engine.OpenVideoAsync(media);
            using VideoFrame picture = Assert.IsType<VideoFrame>(await video.ReadFrameAsync());
            Assert.Equal(48, picture.Format.Width);
            Assert.Equal(32, picture.Format.Height);
        }

        [Fact]
        public async Task OriginalWaveFormatMustMatchTheOuterSampleEntry()
        {
            byte[] file = await ReadAsync();
            "alac"u8.CopyTo(file.AsSpan(Mp4TestData.PayloadOffset(file, "frma"), 4));
            await RejectAsync<InvalidDataException>(file);
        }

        [Fact]
        public async Task UnsupportedSoundDescriptionVersionIsExplicit()
        {
            byte[] file = await ReadAsync();
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(Mp4TestData.PayloadOffset(file, "mp4a") + 8), 3);
            await RejectAsync<NotSupportedException>(file);
        }

        private static async Task<byte[]> ReadAsync() => await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "Data", "Metadata", "header-dates-future.mov"));

        private static async Task RejectAsync<T>(byte[] file) where T : Exception
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using TrackingRandomAccessSource source = new(file, 7);
            await Assert.ThrowsAsync<T>(async () => await Mp4Reader.OpenAsync(source, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }
    }
}
