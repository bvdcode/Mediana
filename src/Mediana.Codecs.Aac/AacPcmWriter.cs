// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Aac
{
    internal static class AacPcmWriter
    {
        public static void WriteChannel(ReadOnlySpan<double> samples, Span<float> output, int channelIndex, int channels)
        {
            if (output.IsEmpty)
            {
                foreach (double sample in samples)
                {
                    if (!float.IsFinite((float)sample))
                    {
                        throw new InvalidDataException("AAC synthesis produced a nonfinite PCM sample.");
                    }
                }
                return;
            }
            if (channels <= 2 && Sse2.IsSupported && samples.Length % Vector256<double>.Count == 0)
            {
                WriteChannelPairs(samples, output, channelIndex);
                return;
            }
            for (int index = 0; index < samples.Length; index++)
            {
                float value = (float)samples[index];
                if (!float.IsFinite(value))
                {
                    throw new InvalidDataException("AAC synthesis produced a nonfinite PCM sample.");
                }
                output[index * channels + channelIndex] = value;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<float> Narrow(Vector256<double> samples)
        {
            if (Avx.IsSupported)
            {
                return Avx.ConvertToVector128Single(samples);
            }
            return Vector128.Narrow(samples.GetLower(), samples.GetUpper());
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void WriteChannelPairs(ReadOnlySpan<double> samples, Span<float> output, int channelIndex)
        {
            ReadOnlySpan<Vector256<double>> source = MemoryMarshal.Cast<double, Vector256<double>>(samples);
            Vector128<int> finite = Vector128<int>.AllBitsSet;
            Span<Vector128<float>> destination = MemoryMarshal.Cast<float, Vector128<float>>(output);
            if (channelIndex == 0)
            {
                for (int i = 0; i < source.Length; i++)
                {
                    Vector128<float> values = Narrow(source[i]);
                    finite &= Vector128.LessThanOrEqual(Vector128.Abs(values), Vector128.Create(float.MaxValue)).AsInt32();
                    destination[i] = values;
                }
            }
            else
            {
                // The first half contains the left channel. Expand from the end to interleave in place.
                for (int i = source.Length - 1; i >= 0; i--)
                {
                    Vector128<float> right = Narrow(source[i]);
                    finite &= Vector128.LessThanOrEqual(Vector128.Abs(right), Vector128.Create(float.MaxValue)).AsInt32();
                    Vector128<float> left = destination[i];
                    destination[i * 2] = Sse.UnpackLow(left, right);
                    destination[i * 2 + 1] = Sse.UnpackHigh(left, right);
                }
            }
            if (finite != Vector128<int>.AllBitsSet)
            {
                throw new InvalidDataException("AAC synthesis produced a nonfinite PCM sample.");
            }
        }
    }
}
