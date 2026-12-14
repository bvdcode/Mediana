// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Transforms
{
    internal static class MpegAudioSynthesis
    {
        public const int Subbands = 32;
        public const int HistoryLength = 1024;
        private static readonly float[] Window = CreateWindow();

        public static void Process(ReadOnlySpan<double> subbands, Span<float> history, ref int position,
            Span<float> output, int channels, int channel)
        {
            Span<double> samples = stackalloc double[32];
            Span<float> summed = stackalloc float[32];
            int slots = subbands.Length / Subbands;
            for (int time = 0; time < slots; time++)
            {
                for (int subband = 0; subband < 32; subband++)
                {
                    samples[subband] = subbands[subband * slots + time];
                }
                position = (position - 64) & 1023;
                Dct32.Transform(samples);
                for (int index = 0; index < 16; index++)
                {
                    history[position + index] = (float)samples[16 + index];
                    history[position + 48 + index] = (float)-samples[index];
                }
                history[position + 16] = 0;
                for (int index = 0; index < 31; index++)
                {
                    history[position + 17 + index] = (float)-samples[31 - index];
                }
                ApplyWindow(history, position, summed);
                int start = time * Subbands * channels + channel;
                if (channels == 1)
                {
                    summed.CopyTo(output[start..]);
                }
                else
                {
                    for (int sample = 0; sample < Subbands; sample++)
                    {
                        output[start + sample * channels] = summed[sample];
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void ApplyWindow(ReadOnlySpan<float> history, int position, Span<float> summed)
        {
            ReadOnlySpan<Vector256<float>> samples = MemoryMarshal.Cast<float, Vector256<float>>(history);
            ReadOnlySpan<Vector256<float>> window = MemoryMarshal.Cast<float, Vector256<float>>(Window);
            Span<Vector256<float>> result = MemoryMarshal.Cast<float, Vector256<float>>(summed);
            Vector256<float> a = Vector256<float>.Zero;
            Vector256<float> b = Vector256<float>.Zero;
            Vector256<float> c = Vector256<float>.Zero;
            Vector256<float> d = Vector256<float>.Zero;
            for (int block = 0; block < 16; block++)
            {
                // Each pair of subband blocks uses history offsets 0 and 96 in a 128-sample step.
                int offset = (position + block * 64 + (block & 1) * 32) & (HistoryLength - 1);
                int source = offset / Vector256<float>.Count;
                int coefficient = block * 4;
                a += samples[source] * window[coefficient];
                b += samples[source + 1] * window[coefficient + 1];
                c += samples[source + 2] * window[coefficient + 2];
                d += samples[source + 3] * window[coefficient + 3];
            }
            Vector256<float> valid = Vector256.IsFinite(a) & Vector256.IsFinite(b) & Vector256.IsFinite(c) & Vector256.IsFinite(d);
            if (valid.AsInt32() != Vector256<int>.AllBitsSet)
            {
                throw new InvalidDataException("MPEG audio synthesis produced a nonfinite PCM sample.");
            }
            result[0] = a;
            result[1] = b;
            result[2] = c;
            result[3] = d;
        }

        private static float[] CreateWindow()
        {
            ReadOnlySpan<int> coefficients = MpegAudioSynthesisWindow.Coefficients;
            float[] result = new float[coefficients.Length];
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = coefficients[index] / 65536.0f;
            }
            return result;
        }
    }
}
