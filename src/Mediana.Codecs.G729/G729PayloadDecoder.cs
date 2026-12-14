// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Codecs.G729
{
    /// <summary>Stateful, allocation-free decoding of G.729 and G.729 Annex A speech frames into mono PCM16.</summary>
    public class G729PayloadDecoder
    {
        private const int Subframe = G729Excitation.SubframeSamples;
        private const int Order = G729SpectralDecoder.Order;
        private readonly G729SpectralDecoder spectral = new();
        private readonly G729Excitation excitation = new();
        private readonly G729PostFilter postFilter = new();
        private readonly short[] synthesis = new short[Order + G729Speech.SamplesPerFrame];

        /// <summary>Decodes consecutive 10-byte speech frames, each producing 80 PCM samples.</summary>
        public int Decode(ReadOnlySpan<byte> input, Span<short> output, CancellationToken cancellationToken = default)
        {
            int frames = G729Speech.GetFrameCount(input.Length);
            int samples = ValidateOutput(frames, output);
            for (int i = 0; i < frames; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                G729Frame frame = G729Frame.Read(input[(i * G729Speech.BytesPerFrame)..]);
                DecodeFrame(frame, output.Slice(i * G729Speech.SamplesPerFrame, G729Speech.SamplesPerFrame), erased: false);
            }
            return samples;
        }

        /// <summary>Reconstructs missing 10 ms frames using the current decoder state.</summary>
        public int Conceal(int missingFrames, Span<short> output, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(missingFrames);
            int samples = ValidateOutput(missingFrames, output);
            for (int i = 0; i < missingFrames; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DecodeFrame(default, output.Slice(i * G729Speech.SamplesPerFrame, G729Speech.SamplesPerFrame), erased: true);
            }
            return samples;
        }

        public void Reset()
        {
            spectral.Reset();
            excitation.Reset();
            postFilter.Reset();
            synthesis.AsSpan().Clear();
        }

        private static int ValidateOutput(int frames, Span<short> output)
        {
            int samples = checked(frames * G729Speech.SamplesPerFrame);
            if (samples > output.Length)
            {
                throw new ArgumentException("The PCM destination is too short for the G.729 frames.", nameof(output));
            }
            return samples;
        }

        private void DecodeFrame(G729Frame frame, Span<short> output, bool erased)
        {
            Span<short> first = stackalloc short[Order + 1];
            Span<short> second = stackalloc short[Order + 1];
            spectral.Decode(frame, erased, first, second);
            int pitch1 = excitation.WriteSubframe(frame.First, first: true, erased, frame.PitchParityError, synthesis, first);
            int pitch2 = excitation.WriteSubframe(frame.Second, first: false, erased, badParity: false, synthesis.AsSpan(Subframe), second);
            excitation.Advance();

            postFilter.Apply(synthesis.AsSpan(0, Order + Subframe), first, pitch1, output[..Subframe]);
            postFilter.Apply(synthesis.AsSpan(Subframe), second, pitch2, output[Subframe..]);
            synthesis.AsSpan(G729Speech.SamplesPerFrame, Order).CopyTo(synthesis);
        }
    }
}
