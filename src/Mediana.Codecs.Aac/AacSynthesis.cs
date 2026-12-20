// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Aac
{
    internal static class AacSynthesis
    {
        public static void DrainOverlap(Span<double> overlap, Span<double> output, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<Vector<double>> history = MemoryMarshal.Cast<double, Vector<double>>(overlap);
            Span<Vector<double>> samples = MemoryMarshal.Cast<double, Vector<double>>(output);
            for (int index = 0; index < samples.Length; index++)
            {
                samples[index] = history[index] * (1.0 / 32768);
            }
            overlap.Clear();
        }

        public static void Process(ReadOnlySpan<double> spectrum, int sequence, int shape, int previousShape,
            Span<double> overlap, Span<double> output, Span<double> time, Span<Complex> work,
            CancellationToken cancellationToken)
        {
            if (spectrum.Length != 1024 || overlap.Length != 1024 || output.Length != 1024 || time.Length != 2048)
            {
                throw new ArgumentException("AAC synthesis requires a complete 1024-sample channel.");
            }
            switch (sequence)
            {
                case 0:
                case 1:
                case 3:
                    if (sequence == 0 && Avx2.IsSupported)
                    {
                        AacImdct.SynthesizeLongAvx(spectrum, work, overlap, output, previousShape, shape, cancellationToken);
                        return;
                    }
                    AacImdct.Transform(spectrum, time, work, cancellationToken);
                    AacWindowing.ApplyLong(time, sequence, shape, previousShape);
                    break;
                case 2:
                    time.Clear();
                    Span<double> block = stackalloc double[256];
                    ReadOnlySpan<double> left = AacWindows.Get(128, previousShape);
                    ReadOnlySpan<double> current = AacWindows.Get(128, shape);
                    for (int window = 0; window < 8; window++)
                    {
                        AacImdct.Transform(spectrum.Slice(window * 128, 128), block, work, cancellationToken);
                        int start = 448 + window * 128;
                        AddWindow(time.Slice(start, 256), block, left, current);
                        left = current;
                    }
                    break;
                default:
                    throw new InvalidDataException("The AAC window sequence is invalid.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<Vector<double>> input = MemoryMarshal.Cast<double, Vector<double>>(time);
            Span<Vector<double>> history = MemoryMarshal.Cast<double, Vector<double>>(overlap);
            Span<Vector<double>> samples = MemoryMarshal.Cast<double, Vector<double>>(output);
            for (int index = 0; index < samples.Length; index++)
            {
                samples[index] = (history[index] + input[index]) * (1.0 / 32768);
                history[index] = input[samples.Length + index];
            }
        }

        private static void AddWindow(Span<double> output, ReadOnlySpan<double> block, ReadOnlySpan<double> left,
            ReadOnlySpan<double> right)
        {
            if (Vector256.IsHardwareAccelerated)
            {
                Span<Vector256<double>> samples = MemoryMarshal.Cast<double, Vector256<double>>(output);
                ReadOnlySpan<Vector256<double>> time = MemoryMarshal.Cast<double, Vector256<double>>(block);
                ReadOnlySpan<Vector256<double>> previous = MemoryMarshal.Cast<double, Vector256<double>>(left);
                ReadOnlySpan<Vector256<double>> current = MemoryMarshal.Cast<double, Vector256<double>>(right);
                int half = previous.Length;
                for (int i = 0; i < half; i++)
                {
                    samples[i] += time[i] * previous[i];
                    samples[half + i] += time[half + i] *
                        Vector256.Shuffle(current[half - i - 1], Vector256.Create(3L, 2L, 1L, 0L));
                }
                return;
            }
            for (int index = 0; index < 128; index++)
            {
                output[index] += block[index] * left[index];
                output[128 + index] += block[128 + index] * right[127 - index];
            }
        }
    }
}
