// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Tests
{
    public class AacConfigurationTests
    {
        [Theory]
        [InlineData(0, 96000)]
        [InlineData(1, 88200)]
        [InlineData(2, 64000)]
        [InlineData(3, 48000)]
        [InlineData(4, 44100)]
        [InlineData(5, 32000)]
        [InlineData(6, 24000)]
        [InlineData(7, 22050)]
        [InlineData(8, 16000)]
        [InlineData(9, 12000)]
        [InlineData(10, 11025)]
        [InlineData(11, 8000)]
        [InlineData(12, 7350)]
        public void IndexedRatesAndChannelConfigurationsAreExplicit(int index, int rate)
        {
            for (int channels = 1; channels <= 7; channels++)
            {
                byte[] bytes = [(byte)(0x10 | index >> 1), (byte)(index << 7 | channels << 3)];
                AacConfiguration value = AacConfiguration.ReadAudioSpecificConfig(bytes, out string? reason)!;
                Assert.Null(reason);
                Assert.Equal(index, value.FrequencyIndex);
                Assert.Equal(rate, value.SampleRate);
                Assert.Equal(channels, value.ChannelConfiguration);
                Assert.Equal(channels == 7 ? 8 : channels, value.ChannelCount);
                Assert.Equal(1024, value.SamplesPerFrame);
                AacConfiguration created = AacConfiguration.Create(rate, channels);
                Assert.Equal(bytes, created.ToAudioSpecificConfig());
            }
        }

        [Fact]
        public void AbsentSbrExtensionMatchesTheBaseConfiguration()
        {
            AacConfiguration value = AacConfiguration.ReadAudioSpecificConfig([0x11, 0x88, 0x56, 0xe5, 0], out string? reason)!;
            Assert.Null(reason);
            Assert.Equal(48000, value.SampleRate);
            Assert.Equal(1, value.ChannelCount);
            Assert.False(value.SpectralBandReplication);
        }

        [Theory]
        [InlineData("2C0A8800", 16000, 32000, 1, null)]
        [InlineData("2C128800", 16000, 32000, 2, null)]
        [InlineData("EC0A8800", 16000, 32000, 1, true)]
        [InlineData("2B8A0800", 22050, 44100, 1, null)]
        [InlineData("2B920800", 22050, 44100, 2, null)]
        [InlineData("EB8A0800", 22050, 44100, 1, true)]
        [InlineData("2B098800", 24000, 48000, 1, null)]
        [InlineData("2B118800", 24000, 48000, 2, null)]
        [InlineData("EB098800", 24000, 48000, 1, true)]
        [InlineData("118856E580", 48000, 96000, 1, null)]
        [InlineData("138856E5A0", 22050, 44100, 1, null)]
        [InlineData("138856E5A54880", 22050, 44100, 1, true)]
        [InlineData("130856E59D4800", 24000, 48000, 1, false)]
        [InlineData("2B0B0800", 24000, 24000, 1, null)]
        [InlineData("2B130800", 24000, 24000, 2, null)]
        [InlineData("130856E5B54800", 24000, 24000, 1, false)]
        [InlineData("131056E5B54800", 24000, 24000, 2, false)]
        public void EnhancementConfigurationsPreserveCoreOutputAndPsSignaling(string hex,
            int coreRate, int outputRate, int channels, bool? ps)
        {
            byte[] bytes = Convert.FromHexString(hex);
            AacConfiguration value = AacConfiguration.ReadAudioSpecificConfig(bytes, out string? reason)!;
            Assert.Null(reason);
            Assert.NotNull(value);
            Assert.Equal(coreRate, value.SampleRate);
            Assert.Equal(outputRate, value.OutputSampleRate);
            Assert.Equal(outputRate, value.ExtensionSampleRate);
            Assert.Equal(channels, value.ChannelCount);
            Assert.True(value.SpectralBandReplication);
            Assert.Equal(ps, value.ParametricStereo);
            Assert.Equal(1024, value.SamplesPerFrame);
            Assert.Equal(1024 * (outputRate / coreRate), value.OutputSamplesPerFrame);
            Assert.Equal(bytes, value.ToAudioSpecificConfig());
        }

        [Theory]
        [InlineData(new byte[] { 0x11, 0x80 })]
        [InlineData(new byte[] { 0x11, 0x8c })]
        [InlineData(new byte[] { 0x11, 0x88, 0, 1 })]
        public void UnsupportedToolsDoNotBecomePlainLc(byte[] bytes)
        {
            Assert.Null(AacConfiguration.ReadAudioSpecificConfig(bytes, out string? reason));
            Assert.NotNull(reason);
        }

        [Theory]
        [InlineData("12100000000000000000000000000000", 44100, null)]
        [InlineData("118856E5800000", 96000, true)]
        [InlineData("118856E50000", 48000, false)]
        public void CompatibleConfigurationRetainsSignalingWithZeroPadding(string hex, int outputRate, bool? sbr)
        {
            byte[] bytes = Convert.FromHexString(hex);
            AacConfiguration configuration = Assert.IsType<AacConfiguration>(
                AacConfiguration.ReadAudioSpecificConfig(bytes, out string? reason));
            Assert.Null(reason);
            Assert.Equal(outputRate, configuration.OutputSampleRate);
            Assert.Equal(sbr, configuration.SpectralBandReplication);
            Assert.True(configuration.RecoveredZeroPadding);
            Assert.Equal(bytes, configuration.ToAudioSpecificConfig());
            Assert.Null(AacConfiguration.ReadAudioSpecificConfig(bytes, MediaValidationMode.Strict, out reason));
            Assert.NotNull(reason);
        }

        [Fact]
        public void PaddedAacDecoderReportsRecoveryOnceAtOpen()
        {
            EncodedStreamInfo stream = new(0, MediaKind.Audio, "aac", StreamFormats.Aac, new(1, 44100),
                Convert.FromHexString("12100000000000000000000000000000"));
            MediaBufferAllocator allocator = new(1024 * 1024);
            List<string> warnings = [];
            AacDecoderFactory factory = new(MediaValidationMode.Compatible, warnings.Add);
            Assert.Null(factory.GetUnsupportedReason(stream));
            using (IMediaCodec<MediaPacket, AudioFrame> decoder = factory.Create(stream, allocator))
            {
                _ = factory.CreateRandomAccessInspector(stream);
                Assert.Contains("zero padding", Assert.Single(warnings), StringComparison.Ordinal);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.NotNull(new AacDecoderFactory(MediaValidationMode.Strict).GetUnsupportedReason(stream));
        }

        [Theory]
        [InlineData(new byte[0])]
        [InlineData(new byte[] { 0x11 })]
        [InlineData(new byte[] { 0x29, 0x88 })]
        [InlineData(new byte[] { 0x11, 0x88, 0x56, 0xe5, 0xe8 })]
        [InlineData(new byte[] { 0x16, 0x88 })]
        [InlineData(new byte[] { 0x17, 0x08 })]
        [InlineData(new byte[] { 0x11, 0x88, 0x56, 0xe5 })]
        [InlineData(new byte[] { 0x11, 0x88, 0x56, 0xe5, 1 })]
        public void TruncatedReservedAndNonzeroPaddingAreRejected(byte[] bytes) =>
            Assert.Throws<InvalidDataException>(() => AacConfiguration.ReadAudioSpecificConfig(bytes, out _));
    }
}
