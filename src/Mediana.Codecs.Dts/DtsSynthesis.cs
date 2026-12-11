// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Mediana.Codecs.Transforms;

namespace Mediana.Codecs.Dts
{
    internal static class DtsSynthesis
    {
        private static readonly double[] Factors = CreateFactors();
        private static readonly double PcmScale = 1 / (65536 * Math.Sqrt(2));

        public static void Apply(ReadOnlySpan<double> bands, Span<double> history, bool perfect,
            Span<float> output, int channel, int channels, double gain)
        {
            Span<double> x = history[..512], z = history[512..];
            for (int i = 0; i < 32; i++) { x[i] = bands[i] * Factors[i]; }
            Dct32.Transform(x[..32]);
            for (int i = 0; i < 31; i++) { x[i] += x[i + 1]; }
            ReadOnlySpan<double> filter = perfect ? DtsFilterTables.Perfect : DtsFilterTables.NonPerfect;
            if (Vector128.IsHardwareAccelerated)
            {
                FilterVector(x, z, filter, output, channel, channels, gain);
            }
            else
            {
                FilterScalar(x, z, filter, output, channel, channels, gain);
            }
            x[..480].CopyTo(x[32..]);
        }

        private static void FilterScalar(ReadOnlySpan<double> x, Span<double> z, ReadOnlySpan<double> filter,
            Span<float> output, int channel, int channels, double gain)
        {
            for (int i = 0; i < 32; i++)
            {
                double first = z[i], second = z[i + 32];
                for (int j = 0; j < 512; j += 64)
                {
                    first += filter[i + j] * (x[i + j] - x[j + 31 - i]);
                    second += filter[i + j + 32] * (-x[i + j] - x[j + 31 - i]);
                }
                output[i * channels + channel] = (float)(first * PcmScale * gain);
                z[i] = second;
                z[i + 32] = 0;
            }
        }

        private static void FilterVector(ReadOnlySpan<double> x, Span<double> z, ReadOnlySpan<double> filter,
            Span<float> output, int channel, int channels, double gain)
        {
            const int bandCount = 32;
            int lanes = Vector128<double>.Count;
            Vector128<double> scale = Vector128.Create(PcmScale);
            Vector128<double> gains = Vector128.Create(gain);
            ref readonly double samples = ref MemoryMarshal.GetReference(x);
            ref readonly double coefficients = ref MemoryMarshal.GetReference(filter);
            ref double delay = ref MemoryMarshal.GetReference(z);
            for (int i = 0; i < bandCount; i += lanes)
            {
                Vector128<double> first = Vector128.LoadUnsafe(in delay, (nuint)i);
                Vector128<double> second = Vector128.LoadUnsafe(in delay, (nuint)(i + bandCount));
                for (int j = 0; j < x.Length; j += 2 * bandCount)
                {
                    int index = i + j;
                    Vector128<double> forward = Vector128.LoadUnsafe(in samples, (nuint)index);
                    Vector128<double> backward = Vector128.LoadUnsafe(in samples, (nuint)(j + bandCount - lanes - i));
                    Vector128<double> mirrored = Sse2.IsSupported
                        ? Sse2.Shuffle(backward, backward, 1)
                        : Vector128.Shuffle(backward, Vector128.Create(1L, 0L));
                    first += Vector128.LoadUnsafe(in coefficients, (nuint)index) * (forward - mirrored);
                    second += Vector128.LoadUnsafe(in coefficients, (nuint)(index + bandCount)) * (-forward - mirrored);
                }
                Vector128<float> pcm = Vector128.Narrow(first * scale * gains, Vector128<double>.Zero);
                int offset = i * channels + channel;
                output[offset] = pcm.ToScalar();
                output[offset + channels] = pcm.GetElement(1);
                second.StoreUnsafe(ref delay, (nuint)i);
                Vector128<double>.Zero.StoreUnsafe(ref delay, (nuint)(i + bandCount));
            }
        }

        public static void LowFrequency(ReadOnlySpan<double> samples, Span<double> history, int decimation,
            Span<float> output, int channel, int channels, double gain)
        {
            ReadOnlySpan<double> filter = decimation == 64 ? DtsFilterTables.Lfe64 : DtsFilterTables.Lfe128;
            int taps = 512 / decimation;
            int sampleIndex = 0;
            foreach (double sample in samples)
            {
                history[..(taps - 1)].CopyTo(history[1..]);
                history[0] = sample;
                for (int phase = 0; phase < decimation; phase++)
                {
                    double sum = 0;
                    for (int tap = 0; tap < taps; tap++) { sum += history[tap] * filter[phase + tap * decimation]; }
                    int position = (sampleIndex * decimation + phase) * channels + channel;
                    if (position < output.Length) { output[position] = (float)(sum * gain / 8388608); }
                }
                sampleIndex++;
            }
        }

        private static double[] CreateFactors()
        {
            double[] result = new double[32];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = 0.25 / Math.Cos(Math.PI * (i + 0.5) / 64);
            }
            return result;
        }
    }
}
