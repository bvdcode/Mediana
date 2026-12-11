// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Flac
{
    internal static class FlacFixedPredictor
    {
        public static long Predict(ReadOnlySpan<long> samples, int index, int order, int shift = 0) => order switch
        {
            0 => 0,
            1 => samples[index - 1] >> shift,
            2 => 2 * (samples[index - 1] >> shift) - (samples[index - 2] >> shift),
            3 => 3 * ((samples[index - 1] >> shift) - (samples[index - 2] >> shift)) + (samples[index - 3] >> shift),
            4 => 4 * ((samples[index - 1] >> shift) + (samples[index - 3] >> shift))
                - 6 * (samples[index - 2] >> shift) - (samples[index - 4] >> shift),
            _ => throw new InvalidDataException("The FLAC fixed predictor order is invalid.")
        };
    }
}
