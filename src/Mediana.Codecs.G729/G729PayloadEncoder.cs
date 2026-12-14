// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;
using static Mediana.Codecs.G729.G729Codebook;
using static Mediana.Codecs.G729.G729EncoderFilters;

namespace Mediana.Codecs.G729
{
    /// <summary>Stateful G.729 speech encoder for mono PCM16 at 8 kHz and complete 80-sample blocks.</summary>
    public class G729PayloadEncoder
    {
        /// <summary>Leading decoded samples introduced by the analysis lookahead.</summary>
        public const int PrimingSamples = G729LpcAnalysis.DelaySamples;
        private const int FrameSamples = G729Speech.SamplesPerFrame;
        private const int Order = G729SpectralState.Order;
        private const int WindowSamples = G729LpcAnalysis.WindowSamples;
        private const int SpeechStart = WindowSamples - FrameSamples - PrimingSamples;
        private readonly G729LpcAnalysis analysis = new();
        private readonly G729SpectralState spectral = new();
        private readonly G729GainState gains = new();
        private readonly G729PitchTaming taming = new();
        private readonly float[] speech = new float[WindowSamples];
        private readonly float[] weightedSpeech = new float[MaximumPitch + FrameSamples];
        private readonly short[] excitation = new short[HistorySamples + FrameSamples];
        private readonly float[] weightedError = new float[Order];
        private int sharpening = MinimumSharpening;

        /// <summary>Writes one 10-byte payload per input block. Supply zero samples to drain the final lookahead.</summary>
        public int Encode(ReadOnlySpan<short> input, Span<byte> output, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (input.Length % FrameSamples != 0)
            {
                throw new ArgumentException("G.729 encoding requires complete 80-sample blocks.", nameof(input));
            }
            int frames = input.Length / FrameSamples;
            int bytes = frames * G729Speech.BytesPerFrame;
            if (output.Length < bytes)
            {
                throw new ArgumentException("The encoded destination is too short for the G.729 frames.", nameof(output));
            }

            for (int i = 0; i < frames; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EncodeFrame(input.Slice(i * FrameSamples, FrameSamples), output.Slice(i * G729Speech.BytesPerFrame, G729Speech.BytesPerFrame));
            }
            return bytes;
        }

        public void Reset()
        {
            analysis.Reset();
            spectral.Reset();
            gains.Reset();
            taming.Reset();
            sharpening = MinimumSharpening;
            speech.AsSpan().Clear();
            weightedSpeech.AsSpan().Clear();
            excitation.AsSpan().Clear();
            weightedError.AsSpan().Clear();
        }

        private void EncodeFrame(ReadOnlySpan<short> input, Span<byte> output)
        {
            analysis.Preprocess(input, speech.AsSpan(WindowSamples - FrameSamples));
            Span<float> frequencies = stackalloc float[Order];
            analysis.Analyze(speech, frequencies);
            G729Frame frame = G729SpectralQuantizer.Quantize(spectral, frequencies);
            Span<short> firstLpc = stackalloc short[Order + 1];
            Span<short> secondLpc = stackalloc short[Order + 1];
            spectral.Decode(frame, erased: false, firstLpc, secondLpc);

            Span<float> firstFilter = stackalloc float[Order];
            Span<float> secondFilter = stackalloc float[Order];
            SetWeightedFilter(firstLpc, firstFilter);
            SetWeightedFilter(secondLpc, secondFilter);

            Span<float> residual = stackalloc float[FrameSamples];
            ComputeResidual(firstLpc, firstFilter, 0, residual[..SubframeSamples]);
            ComputeResidual(secondLpc, secondFilter, SubframeSamples, residual[SubframeSamples..]);
            int openPitch = G729PitchSearch.OpenLoop(weightedSpeech);

            G729Subframe first = EncodeSubframe(firstFilter, residual[..SubframeSamples], 0, openPitch, out int closedPitch);
            G729Subframe second = EncodeSubframe(secondFilter, residual[SubframeSamples..], SubframeSamples, closedPitch, out _);
            (frame with { First = first, Second = second }).Write(output);

            speech.AsSpan(FrameSamples).CopyTo(speech);
            weightedSpeech.AsSpan(FrameSamples).CopyTo(weightedSpeech);
            excitation.AsSpan(FrameSamples).CopyTo(excitation);
        }

        private void ComputeResidual(ReadOnlySpan<short> lpc, ReadOnlySpan<float> filter, int offset, Span<float> output)
        {
            Span<float> reversed = stackalloc float[Order];
            for (int i = 0; i < Order; i++)
            {
                reversed[i] = lpc[Order - i] / 4096f;
            }

            int frameStart = SpeechStart + offset - Order;
            for (int i = 0; i < output.Length; i++)
            {
                float sample = Residual(speech.AsSpan(frameStart + i), reversed);
                output[i] = sample;
                excitation[HistorySamples + offset + i] = RoundPcm(sample);
            }

            Span<float> lowPass = stackalloc float[Order];
            for (int i = 0; i < Order - 1; i++)
            {
                lowPass[i] = filter[i] - 0.7f * filter[i + 1];
            }
            lowPass[^1] = filter[^1] - 0.7f;
            Synthesize(lowPass, output, weightedSpeech.AsSpan(MaximumPitch + offset - Order));
        }

        private G729Subframe EncodeSubframe(ReadOnlySpan<float> filter, ReadOnlySpan<float> residual, int offset,
            int startingPitch, out int pitch)
        {
            Span<float> targetWork = stackalloc float[Order + SubframeSamples];
            weightedError.CopyTo(targetWork);
            Synthesize(filter, residual, targetWork);
            ReadOnlySpan<float> target = targetWork[Order..];
            Span<float> impulse = stackalloc float[SubframeSamples];
            WeightedImpulse(filter, impulse);
            Span<float> backward = stackalloc float[SubframeSamples];
            BackwardTarget(target, impulse, backward);

            int excitationOffset = HistorySamples + offset;
            int pitchIndex = G729PitchSearch.ClosedLoop(excitation, excitationOffset, backward, startingPitch,
                first: offset == 0, out pitch, out int fraction);
            Span<short> adaptive = excitation.AsSpan(excitationOffset, SubframeSamples);
            Span<float> filteredAdaptive = stackalloc float[SubframeSamples];
            FilterVector(adaptive, filter, 1f, filteredAdaptive);
            bool tame = taming.NeedsTaming(pitch, fraction);
            float pitchGain = Math.Clamp(Dot(target, filteredAdaptive) / MathF.Max(1f, Dot(filteredAdaptive, filteredAdaptive)),
                0f, tame ? G729PitchTaming.MaximumTamedGain : 1.2f);
            Span<float> fixedTarget = stackalloc float[SubframeSamples];
            for (int i = 0; i < SubframeSamples; i++)
            {
                fixedTarget[i] = target[i] - pitchGain * filteredAdaptive[i];
            }

            int code = G729InnovationSearch.Find(fixedTarget, impulse, pitch, sharpening, out int signs);
            Span<short> innovation = stackalloc short[SubframeSamples];
            WriteInnovation(code, signs, pitch, sharpening, innovation);
            Span<float> filteredInnovation = stackalloc float[SubframeSamples];
            FilterVector(innovation, filter, 1f / 8192f, filteredInnovation);
            int gain = gains.Quantize(innovation, target, filteredAdaptive, filteredInnovation, tame);
            sharpening = Math.Clamp(gains.PitchGain, MinimumSharpening, MaximumSharpening);
            Combine(adaptive, innovation, gains.PitchGain, gains.InnovationGain);
            float reconstructedPitchGain = gains.PitchGain / 16384f;
            taming.Advance(pitch, reconstructedPitchGain);
            for (int i = 0, j = SubframeSamples - Order; i < Order; i++, j++)
            {
                weightedError[i] = target[j] - reconstructedPitchGain * filteredAdaptive[j] -
                    gains.InnovationGain * 0.5f * filteredInnovation[j];
            }
            return new G729Subframe(pitchIndex, code, signs, gain);
        }

        private static void SetWeightedFilter(ReadOnlySpan<short> lpc, Span<float> reversed)
        {
            Span<short> coefficients = stackalloc short[Order + 1];
            G729LinearPrediction.Expand(lpc, 24576, coefficients);
            for (int i = 0; i < Order; i++)
            {
                reversed[i] = coefficients[Order - i] / 4096f;
            }
        }

        private static void FilterVector(ReadOnlySpan<short> input, ReadOnlySpan<float> filter, float scale, Span<float> output)
        {
            Span<float> values = stackalloc float[SubframeSamples];
            for (int i = 0; i < input.Length; i++)
            {
                values[i] = input[i] * scale;
            }
            Span<float> signal = stackalloc float[Order + SubframeSamples];
            signal[..Order].Clear();
            Synthesize(filter, values, signal);
            signal[Order..].CopyTo(output);
        }

        private static short RoundPcm(float sample) =>
            (short)Math.Clamp(MathF.Round(sample), short.MinValue, short.MaxValue);
    }
}
