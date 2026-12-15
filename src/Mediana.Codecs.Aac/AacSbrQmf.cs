// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Mediana.Core.Memory;

namespace Mediana.Codecs.Aac
{
    internal partial class AacSbrQmf : IDisposable
    {
        private const int AnalysisLength = 320;
        private const int SynthesisRows = 20;
        private int synthesisHead;
        private static readonly double[] HalfRateWindow = CreateHalfRateWindow();
        private static readonly AacFourierPlan AnalysisPlan = new(64);
        private static readonly AacFourierPlan SynthesisPlan = new(128);
        private static readonly Complex[] AnalysisPreRotation = CreateRotation(64, -Math.PI / 64, 0);
        private static readonly Complex[] AnalysisPostRotation = CreateRotation(32, -Math.PI / 128, -Math.PI / 256);
        private static readonly Complex[] SynthesisPreRotation = CreateRotation(64, -255 * Math.PI / 128, 0);
        private static readonly Complex[] SynthesisPostRotation = CreateRotation(128, Math.PI / 128, -127.5 * Math.PI / 128);
        private static readonly Complex[] SingleRatePostRotation = CreateRotation(64, Math.PI / 64, -127.5 * Math.PI / 128);
        private readonly WritableMediaBuffer storage;
        private readonly AacFourierPlan synthesisPlan;
        private readonly Complex[] synthesisPostRotation;

        public AacSbrQmf(MediaBufferAllocator allocator, int synthesisBands = 64)
        {
            (synthesisPlan, synthesisPostRotation) = synthesisBands switch
            {
                32 => (AnalysisPlan, SingleRatePostRotation),
                64 => (SynthesisPlan, SynthesisPostRotation),
                _ => throw new ArgumentOutOfRangeException(nameof(synthesisBands))
            };
            SynthesisBands = synthesisBands;
            storage = allocator.Allocate((AnalysisLength + SynthesisRows * synthesisBands) * sizeof(double));
        }

        public int SynthesisBands { get; }

        public void Analyze(ReadOnlySpan<double> input, Span<Complex> output)
        {
            if (input.Length != 32 || output.Length != 32)
            {
                throw new ArgumentException("SBR analysis requires 32 input samples and 32 output subbands.");
            }
            Span<double> history = MemoryMarshal.Cast<byte, double>(storage.Memory.Span)[..AnalysisLength];
            history[..288].CopyTo(history[32..]);
            if (Avx2.IsSupported)
            {
                AnalyzeAvx(input, output, history);
                return;
            }
            for (int index = 0; index < 32; index++)
            {
                history[31 - index] = input[index] * 32768;
            }
            ReadOnlySpan<Vector<double>> samples = MemoryMarshal.Cast<double, Vector<double>>(history);
            ReadOnlySpan<Vector<double>> weights = MemoryMarshal.Cast<double, Vector<double>>(HalfRateWindow);
            Span<Complex> work = stackalloc Complex[64];
            int stride = 64 / Vector<double>.Count;
            for (int index = 0; index < stride; index++)
            {
                Vector<double> sum = samples[index] * weights[index];
                for (int offset = index + stride; offset < samples.Length; offset += stride)
                {
                    sum += samples[offset] * weights[offset];
                }
                for (int lane = 0; lane < Vector<double>.Count; lane++)
                {
                    int band = index * Vector<double>.Count + lane;
                    Complex factor = AnalysisPreRotation[band];
                    work[AnalysisPlan.Reversed[band]] = new(sum[lane] * factor.Real, sum[lane] * factor.Imaginary);
                }
            }
            AacFourier.Transform(work, AnalysisPlan.Rotations, default);
            for (int band = 0; band < 32; band++)
            {
                output[band] = AacComplex.Multiply(Complex.Conjugate(work[band]), AnalysisPostRotation[band]);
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
            if (Avx2.IsSupported)
            {
                ModulateAvx(input, current);
            }
            else
            {
                Modulate(input, current);
            }
            ReadOnlySpan<double> window = bands == 64 ? AacSbrTables.QmfWindow : HalfRateWindow;
            ApplySynthesisWindow(MemoryMarshal.Cast<double, Vector<double>>(history),
                MemoryMarshal.Cast<double, Vector<double>>(window), MemoryMarshal.Cast<double, Vector<double>>(output));
        }

        private void ApplySynthesisWindow(ReadOnlySpan<Vector<double>> samples, ReadOnlySpan<Vector<double>> weights,
            Span<Vector<double>> destination)
        {
            int stride = destination.Length;
            int head = synthesisHead;
            int Offset(int delta)
            {
                int row = head + delta;
                return (row >= SynthesisRows ? row - SynthesisRows : row) * stride;
            }
            int row0 = Offset(0);
            int row3 = Offset(3);
            int row4 = Offset(4);
            int row7 = Offset(7);
            int row8 = Offset(8);
            int row11 = Offset(11);
            int row12 = Offset(12);
            int row15 = Offset(15);
            int row16 = Offset(16);
            int row19 = Offset(19);
            for (int i = 0; i < stride; i++)
            {
                Vector<double> sum = samples[row0 + i] * weights[i];
                sum += samples[row3 + i] * weights[stride + i];
                sum += samples[row4 + i] * weights[2 * stride + i];
                sum += samples[row7 + i] * weights[3 * stride + i];
                sum += samples[row8 + i] * weights[4 * stride + i];
                sum += samples[row11 + i] * weights[5 * stride + i];
                sum += samples[row12 + i] * weights[6 * stride + i];
                sum += samples[row15 + i] * weights[7 * stride + i];
                sum += samples[row16 + i] * weights[8 * stride + i];
                sum += samples[row19 + i] * weights[9 * stride + i];
                destination[i] = sum * (1.0 / 32768);
            }
        }

        private void Modulate(ReadOnlySpan<Complex> input, Span<double> history)
        {
            int bands = SynthesisBands;
            Span<Complex> work = stackalloc Complex[128];
            work = work[..(2 * bands)];
            // The second half of the spectrum is zero. Bit reversal places these zeros in every odd slot.
            int half = bands / 2;
            for (int band = 0; band < half; band++)
            {
                Complex a = Complex.Conjugate(AacComplex.Multiply(input[band], SynthesisPreRotation[band]));
                Complex b = Complex.Conjugate(AacComplex.Multiply(input[band + half], SynthesisPreRotation[band + half]));
                Complex rotated = new(b.Imaginary, -b.Real);
                int start = synthesisPlan.Reversed[band];
                work[start] = a + b;
                work[start + 1] = a + rotated;
                work[start + 2] = a - b;
                work[start + 3] = a - rotated;
            }
            AacFourier.TransformRemainingStages(work, synthesisPlan.Rotations, default);
            for (int index = 0; index < work.Length; index++)
            {
                Complex value = work[index];
                Complex factor = synthesisPostRotation[index];
                history[index] = (value.Real * factor.Real + value.Imaginary * factor.Imaginary) / 32;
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
