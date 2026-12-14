// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Transforms;

namespace Mediana.Tests
{
    public class MpegAudioSynthesisTests
    {
        [Theory]
        [InlineData(18)]
        [InlineData(36)]
        public void StereoKeepsTheOtherChannelIntactThroughHistoryWraparound(int slots)
        {
            Random random = new(156);
            double[] bands = new double[slots * MpegAudioSynthesis.Subbands];
            float[] mono = new float[bands.Length];
            float[] stereo = new float[bands.Length * 2];
            float[] history = new float[MpegAudioSynthesis.HistoryLength];
            float[] monoHistory = new float[history.Length];
            int position = 0;
            int monoPosition = 0;
            for (int frame = 0; frame < 3; frame++)
            {
                for (int index = 0; index < bands.Length; index++)
                {
                    bands[index] = random.NextDouble() - 0.5;
                }
                Array.Fill(stereo, float.NaN);
                MpegAudioSynthesis.Process(bands, monoHistory, ref monoPosition, mono, 1, 0);
                MpegAudioSynthesis.Process(bands, history, ref position, stereo, 2, 1);
                Assert.Equal(monoPosition, position);
                for (int sample = 0; sample < mono.Length; sample++)
                {
                    Assert.True(float.IsNaN(stereo[2 * sample]));
                    Assert.Equal(mono[sample], stereo[2 * sample + 1]);
                }
            }
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void RejectsNonfinitePcmInEveryWindowLane(float value)
        {
            for (int lane = 0; lane < MpegAudioSynthesis.Subbands; lane++)
            {
                float[] history = new float[MpegAudioSynthesis.HistoryLength];
                history[96 + lane] = value;
                int position = 64;
                Assert.Throws<InvalidDataException>(() => MpegAudioSynthesis.Process(
                    new double[32], history, ref position, new float[32], 1, 0));
            }
        }
    }
}
