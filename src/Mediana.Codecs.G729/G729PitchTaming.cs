// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729Codebook;

namespace Mediana.Codecs.G729
{
    internal class G729PitchTaming
    {
        public const float MaximumTamedGain = 0.95f;
        private const float ErrorThreshold = 60000f;
        private const int InterpolationTaps = 10;
        private readonly float[] history = [1, 1, 1, 1];

        public bool NeedsTaming(int pitch, int fraction)
        {
            int lag = pitch + (fraction > 0 ? 1 : 0);
            int oldest = (lag + InterpolationTaps - 2) / SubframeSamples;
            int newest = Math.Max(0, lag - SubframeSamples - InterpolationTaps) / SubframeSamples;
            return Worst(newest, oldest) > ErrorThreshold;
        }

        public void Advance(int pitch, float gain)
        {
            float error;
            if (pitch < SubframeSamples)
            {
                float once = 1 + gain * history[0];
                error = MathF.Max(once, 1 + gain * once);
            }
            else
            {
                error = 1 + gain * Worst((pitch - SubframeSamples) / SubframeSamples, (pitch - 1) / SubframeSamples);
            }
            history[3] = history[2];
            history[2] = history[1];
            history[1] = history[0];
            history[0] = error;
        }

        public void Reset() => history.AsSpan().Fill(1);

        private float Worst(int newest, int oldest)
        {
            float error = history[newest];
            for (int i = newest + 1; i <= oldest; i++)
            {
                error = MathF.Max(error, history[i]);
            }
            return error;
        }
    }
}
