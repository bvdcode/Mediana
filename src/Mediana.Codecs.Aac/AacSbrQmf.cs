// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core.Memory;

namespace Mediana.Codecs.Aac
{
    internal partial class AacSbrQmf : IDisposable
    {
        private const int AnalysisLength = 320;
        private const int SynthesisRows = 20;
        private int synthesisHead;
        private static readonly double[] HalfRateWindow = CreateHalfRateWindow();
        private static readonly AacFourierPlan FullRatePlan = new(64);
        private static readonly AacFourierPlan HalfRatePlan = new(32);
        private static readonly Complex[] AnalysisPreRotation = CreateRotation(64, -Math.PI / 64, 0);
        private static readonly Complex[] AnalysisPostRotation = CreateRotation(32, -Math.PI / 128, -Math.PI / 256);
        private static readonly Complex[] SynthesisPreRotation = CreateRotation(64, Math.PI / 128, -127.5 * Math.PI / 128);
        private static readonly Complex[] SynthesisPostRotation = CreateRotation(64, -Math.PI / 128, 0);
        private readonly WritableMediaBuffer storage;
        private readonly AacFourierPlan synthesisPlan;
        private readonly Complex[] synthesisPostRotation;

        public AacSbrQmf(MediaBufferAllocator allocator, int synthesisBands = 64)
        {
            (synthesisPlan, synthesisPostRotation) = synthesisBands switch
            {
                32 => (HalfRatePlan, AnalysisPreRotation),
                64 => (FullRatePlan, SynthesisPostRotation),
                _ => throw new ArgumentOutOfRangeException(nameof(synthesisBands))
            };
            SynthesisBands = synthesisBands;
            storage = allocator.Allocate((AnalysisLength + SynthesisRows * synthesisBands) * sizeof(double));
        }

        public int SynthesisBands { get; }

        public AacSbrQmf ForkSynthesis(MediaBufferAllocator allocator)
        {
            AacSbrQmf other = new(allocator, SynthesisBands);
            int offset = AnalysisLength * sizeof(double);
            storage.Span[offset..].CopyTo(other.storage.Span[offset..]);
            other.synthesisHead = synthesisHead;
            return other;
        }

        public void Analyze(ReadOnlySpan<double> input, Span<Complex> output)
        {
            if (input.Length != 32 || output.Length != 32)
            {
                throw new ArgumentException("SBR analysis requires 32 input samples and 32 output subbands.");
            }
            Span<double> history = MemoryMarshal.Cast<byte, double>(storage.Memory.Span)[..AnalysisLength];
            history[..288].CopyTo(history[32..]);
            // The half-bin shift gives X[63-k] = conjugate(X[k]) for real input.
            // Folding the two halves computes just the even bins in a 32-point FFT.
            if (Vector128.IsHardwareAccelerated)
            {
                AnalyzePairs(input, output, history);
                return;
            }
            for (int index = 0; index < 32; index++)
            {
                history[31 - index] = input[index] * 32768;
            }
            Span<Complex> work = stackalloc Complex[32];
            for (int band = 0; band < work.Length; band++)
            {
                double low = 0;
                double high = 0;
                for (int offset = band; offset < AnalysisLength; offset += 64)
                {
                    low += history[offset] * HalfRateWindow[offset];
                    high += history[offset + 32] * HalfRateWindow[offset + 32];
                }
                work[HalfRatePlan.Reversed[band]] = AacComplex.Scale(AnalysisPreRotation[band], low)
                    + AacComplex.Scale(AnalysisPreRotation[band + 32], high);
            }
            AacFourier.Transform(work, HalfRatePlan.Rotations, default);
            for (int index = 0; index < work.Length / 2; index++)
            {
                output[2 * index] = AacComplex.Multiply(Complex.Conjugate(work[index]), AnalysisPostRotation[2 * index]);
                output[2 * index + 1] = AacComplex.Multiply(work[work.Length - index - 1], AnalysisPostRotation[2 * index + 1]);
            }
        }

        public void Synthesize(ReadOnlySpan<Complex> input, Span<double> output)
        {
            int bands = SynthesisBands;
            if (input.Length != bands || output.Length != bands)
            {
                throw new ArgumentException("SBR synthesis requires matching configured subband and output sample counts.");
            }
            Span<double> history = MemoryMarshal.Cast<byte, double>(storage.Memory.Span)[AnalysisLength..];
            synthesisHead = (synthesisHead == 0 ? SynthesisRows : synthesisHead) - 2;
            Span<double> current = history.Slice(synthesisHead * bands, 2 * bands);
            if (Vector128.IsHardwareAccelerated)
            {
                ModulatePairs(input, current);
            }
            else
            {
                Modulate(input, current);
            }
            ReadOnlySpan<double> window = bands == 64 ? AacSbrTables.QmfWindow : HalfRateWindow;
            ApplySynthesisWindow(history, window, output);
        }

        private void ApplySynthesisWindow(ReadOnlySpan<double> history, ReadOnlySpan<double> window, Span<double> destination)
        {
            nuint stride = (nuint)destination.Length;
            nuint head = (nuint)synthesisHead * stride;
            ref double samples = ref MemoryMarshal.GetReference(history);
            ref double weights = ref MemoryMarshal.GetReference(window);
            ref double output = ref MemoryMarshal.GetReference(destination);

            // A 32- or 64-band row holds complete groups of four vectors.
            for (nuint i = 0; i < stride; i += 16)
            {
                nuint row = head + i;
                nuint coefficient = i;
                Vector256<double> a = Vector256.LoadUnsafe(ref samples, row) * Vector256.LoadUnsafe(ref weights, coefficient);
                Vector256<double> b = Vector256.LoadUnsafe(ref samples, row + 4) * Vector256.LoadUnsafe(ref weights, coefficient + 4);
                Vector256<double> c = Vector256.LoadUnsafe(ref samples, row + 8) * Vector256.LoadUnsafe(ref weights, coefficient + 8);
                Vector256<double> d = Vector256.LoadUnsafe(ref samples, row + 12) * Vector256.LoadUnsafe(ref weights, coefficient + 12);
                // Successive taps select history rows 0, 3, 4, 7, ..., 16, 19 relative to the head.
                for (int tap = 1; tap < SynthesisRows / 2; tap++)
                {
                    row += (tap & 1) == 0 ? stride : 3 * stride;
                    if (row >= (nuint)history.Length)
                    {
                        row -= (nuint)history.Length;
                    }
                    coefficient += stride;
                    a += Vector256.LoadUnsafe(ref samples, row) * Vector256.LoadUnsafe(ref weights, coefficient);
                    b += Vector256.LoadUnsafe(ref samples, row + 4) * Vector256.LoadUnsafe(ref weights, coefficient + 4);
                    c += Vector256.LoadUnsafe(ref samples, row + 8) * Vector256.LoadUnsafe(ref weights, coefficient + 8);
                    d += Vector256.LoadUnsafe(ref samples, row + 12) * Vector256.LoadUnsafe(ref weights, coefficient + 12);
                }
                (a * (1.0 / 32768)).StoreUnsafe(ref output, i);
                (b * (1.0 / 32768)).StoreUnsafe(ref output, i + 4);
                (c * (1.0 / 32768)).StoreUnsafe(ref output, i + 8);
                (d * (1.0 / 32768)).StoreUnsafe(ref output, i + 12);
            }
        }

        private void Modulate(ReadOnlySpan<Complex> input, Span<double> history)
        {
            int bands = SynthesisBands;
            Span<Complex> work = stackalloc Complex[64];
            work = work[..bands];
            // At an offset of N samples even subbands turn by -i and odd subbands by +i.
            // Fold the odd frequencies in reverse order so one N-point FFT yields both halves.
            for (int pair = 0; pair < bands / 2; pair++)
            {
                int even = 2 * pair;
                int odd = even + 1;
                int destination = synthesisPlan.Reversed[pair];
                work[destination] = Complex.Conjugate(AacComplex.Multiply(input[even], SynthesisPreRotation[even]));
                work[bands - 1 - destination] = AacComplex.Multiply(input[odd], SynthesisPreRotation[odd]);
            }
            AacFourier.Transform(work, synthesisPlan.Rotations, default);
            for (int index = 0; index < bands; index++)
            {
                Complex value = AacComplex.Multiply(work[index], synthesisPostRotation[index]);
                history[index] = value.Real / 32;
                history[bands + index] = value.Imaginary / 32;
            }
        }

        private static double[] CreateHalfRateWindow()
        {
            ReadOnlySpan<double> window = AacSbrTables.QmfWindow;
            double[] result = new double[AnalysisLength];
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = window[index * 2];
            }
            return result;
        }

        private static Complex[] CreateRotation(int length, double step, double phase)
        {
            Complex[] result = new Complex[length];
            for (int index = 0; index < length; index++)
            {
                (double sine, double cosine) = Math.SinCos(index * step + phase);
                result[index] = new Complex(cosine, sine);
            }
            return result;
        }

        public void Dispose() => storage.Dispose();
    }
}
