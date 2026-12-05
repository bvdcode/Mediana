// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Processing.Audio;

namespace Mediana.Tests
{
    public class AudioDownmixTests
    {
        [Theory]
        [InlineData(false, AudioStorageLayout.Interleaved)]
        [InlineData(false, AudioStorageLayout.Planar)]
        [InlineData(true, AudioStorageLayout.Interleaved)]
        [InlineData(true, AudioStorageLayout.Planar)]
        public void EveryShuffledSpeakerAndCorrelatedPeakPreserveMatrixTimingAndStorage(bool stereo, AudioStorageLayout layout) =>
            AudioDownmixTestInput.Verify(stereo, layout);

        [Theory]
        [InlineData(false, AudioStorageLayout.Interleaved)]
        [InlineData(false, AudioStorageLayout.Planar)]
        [InlineData(true, AudioStorageLayout.Interleaved)]
        [InlineData(true, AudioStorageLayout.Planar)]
        public void SinglePrecisionOutputPreservesEverySpeakerAndPeak(bool stereo, AudioStorageLayout layout) =>
            AudioDownmixTestInput.Verify(stereo, layout, AudioSampleFormat.Float32);

        [Fact]
        public void CommonNormalizationPreservesAsymmetricStereoBalance() => AudioDownmixTestInput.VerifyBalance();

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SideSurroundSpeakersHaveTheSameContributions(bool stereo) =>
            AudioDownmixTestInput.Verify(stereo, AudioStorageLayout.Planar, AudioSampleFormat.Float32, sideSurround: true);

        [Theory]
        [InlineData(AudioSampleFormat.Signed16)]
        [InlineData(AudioSampleFormat.Signed32)]
        public void IntegerMixingRequiresExplicitSampleConversion(AudioSampleFormat sampleFormat)
        {
            AudioFormat input = new(48000, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved, "front-center");
            Assert.Throws<ArgumentOutOfRangeException>(() => AudioDownmix.CreateMono(input, sampleFormat));
        }

        [Theory]
        [InlineData("front-left-of-center")]
        [InlineData("back-center")]
        [InlineData("channel-1")]
        public void UndefinedSpeakersRequireExplicitMatrix(string speaker)
        {
            AudioFormat input = new(48000, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved, speaker);
            Assert.Throws<NotSupportedException>(() => AudioDownmix.CreateMono(input));
            Assert.Throws<NotSupportedException>(() => AudioDownmix.CreateStereo(input));
        }

        [Fact]
        public void UnassignedSurroundChannelsNeedAnExplicitSpeakerInterpretation()
        {
            AudioFormat discrete = new(96000, AudioSampleFormat.Signed32, AudioStorageLayout.Interleaved,
                Enumerable.Range(1, 6).Select(index => $"discrete-{index}").ToArray());
            Assert.Throws<NotSupportedException>(() => new AudioEncodingPcm(discrete, 2));
            IReadOnlyList<string>? order = AudioDownmix.GetConventionalSurroundOrder(discrete);
            Assert.Equal(new[] { "front-left", "front-right", "front-center", "low-frequency", "back-left", "back-right" }, order);
            AudioEncodingPcm preparation = new(discrete, 2, order);
            Assert.Equal(new[] { "front-left", "front-right" }, preparation.OutputFormat.Channels);
            Assert.Equal("discrete-1", discrete.Channels[0]);
            Assert.Null(AudioDownmix.GetConventionalSurroundOrder(preparation.OutputFormat));
        }

        [Fact]
        public void DuplicateSurroundRolesRequireExplicitMatrix()
        {
            AudioFormat input = new(48000, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved, "side-left", "back-left");
            Assert.Throws<NotSupportedException>(() => AudioDownmix.CreateStereo(input));
        }
    }
}
