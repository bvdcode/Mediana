// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729Codebook;

namespace Mediana.Codecs.G729
{
    internal class G729Excitation
    {
        private readonly short[] history = new short[HistorySamples + 2 * SubframeSamples];
        private readonly G729GainState gain = new();
        private int previousLag = 60;
        private int firstLag;
        private int sharpening = MinimumSharpening;
        private ushort random = 21845;

        public int WriteSubframe(G729Subframe parameters, bool first, bool erased, bool badParity, Span<short> synthesis,
            ReadOnlySpan<short> coefficients)
        {
            int pitch = ReadPitch(parameters.Pitch, first, erased || badParity, out int fraction);
            if (first)
            {
                firstLag = pitch;
            }
            int offset = HistorySamples + (first ? 0 : SubframeSamples);
            Span<short> excitation = history.AsSpan(offset, SubframeSamples);
            PredictAdaptive(history, offset, pitch, fraction);
            Span<short> innovation = stackalloc short[SubframeSamples];
            int fixedIndex = erased ? NextRandom() & 8191 : parameters.FixedIndex;
            int signs = erased ? NextRandom() & 15 : parameters.PulseSigns;
            WriteInnovation(fixedIndex, signs, pitch, sharpening, innovation);
            gain.Decode(parameters.GainIndex, innovation, erased);
            sharpening = Math.Clamp(gain.PitchGain, MinimumSharpening, MaximumSharpening);
            Combine(excitation, innovation, gain.PitchGain, gain.InnovationGain);

            if (G729LinearPrediction.Synthesize(coefficients, excitation, synthesis))
            {
                for (int i = 0; i < history.Length; i++)
                {
                    history[i] >>= 2;
                }
                G729LinearPrediction.Synthesize(coefficients, excitation, synthesis);
            }
            return pitch;
        }

        public void Advance() => history.AsSpan(2 * SubframeSamples).CopyTo(history);

        public void Reset()
        {
            gain.Reset();
            history.AsSpan().Clear();
            previousLag = 60;
            sharpening = MinimumSharpening;
            random = 21845;
        }

        private int ReadPitch(int encoded, bool first, bool lost, out int fraction)
        {
            int lag;
            if (lost)
            {
                lag = previousLag;
                fraction = 0;
                previousLag = Math.Min(previousLag + 1, MaximumPitch);
                return lag;
            }

            if (first)
            {
                lag = encoded < 197 ? (encoded + 2) / 3 + 19 : encoded - 112;
                fraction = encoded < 197 ? encoded - 3 * lag + 58 : 0;
            }
            else
            {
                int minimum = Math.Clamp(firstLag - 5, MinimumPitch, MaximumPitch - 9);
                int relative = (encoded + 2) / 3 - 1;
                lag = minimum + relative;
                fraction = encoded - 2 - 3 * relative;
            }
            previousLag = lag;
            return lag;
        }

        private ushort NextRandom()
        {
            random = unchecked((ushort)(random * 31821 + 13849));
            return random;
        }
    }
}
