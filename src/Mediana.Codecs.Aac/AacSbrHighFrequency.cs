// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Aac
{
    internal static partial class AacSbrHighFrequency
    {
        public static void Generate(ReadOnlySpan<Complex> low, Span<Complex> high, AacSbrChannelData data,
            AacSbrFrequencyTables tables, AacSbrPatches patches, Span<double> chirp, Span<int> previousFiltering)
        {
            UpdateChirp(data, tables.NoiseCount, chirp, previousFiltering);
            Span<Complex> first = stackalloc Complex[32];
            Span<Complex> second = stackalloc Complex[32];
            uint predicted = 0;
            int noiseBand = 0;
            int start = data.Grid.Borders[0] * 2 + 2;
            int end = data.Grid.Borders[^1] * 2 + 2;
            for (int band = tables.CrossoverBand; band < tables.StopBand; band++)
            {
                while (band >= tables.Noise[noiseBand + 1])
                {
                    noiseBand++;
                }
                int source = patches.SourceBands[band];
                if (source < 0)
                {
                    for (int slot = start; slot < end; slot++)
                    {
                        high[slot * 64 + band] = Complex.Zero;
                    }
                    continue;
                }
                double gain = chirp[noiseBand];
                if (gain == 0)
                {
                    int limit = tables.Noise[noiseBand + 1];
                    int width = 1;
                    while (band + width < limit && patches.SourceBands[band + width] == source + width)
                    {
                        width++;
                    }
                    for (int slot = start; slot < end; slot++)
                    {
                        low.Slice(slot * 32 + source, width).CopyTo(high[(slot * 64 + band)..]);
                    }
                    band += width - 1;
                    continue;
                }
                if (Vector128.IsHardwareAccelerated && band + 1 < tables.Noise[noiseBand + 1] && patches.SourceBands[band + 1] == source + 1)
                {
                    uint pairMask = 3u << source;
                    if ((predicted & pairMask) != pairMask)
                    {
                        PredictPair(low[source..], first.Slice(source, 2), second.Slice(source, 2));
                        predicted |= pairMask;
                    }
                    GeneratePair(low[source..], high[band..], first.Slice(source, 2), second.Slice(source, 2), gain, start, end);
                    band++;
                    continue;
                }
                uint mask = 1u << source;
                if ((predicted & mask) == 0)
                {
                    Predict(low, source, out first[source], out second[source]);
                    predicted |= mask;
                }
                Complex a = AacComplex.Scale(first[source], gain);
                Complex b = AacComplex.Scale(second[source], gain * gain);
                Complex older = low[(start - 2) * 32 + source];
                Complex previous = low[(start - 1) * 32 + source];
                for (int slot = start; slot < end; slot++)
                {
                    Complex current = low[slot * 32 + source];
                    high[slot * 64 + band] = current + AacComplex.Multiply(a, previous) + AacComplex.Multiply(b, older);
                    older = previous;
                    previous = current;
                }
            }
        }

        private static void UpdateChirp(AacSbrChannelData data, int noiseCount, Span<double> chirp, Span<int> previousFiltering)
        {
            for (int band = 0; band < noiseCount; band++)
            {
                int mode = data.InverseFiltering[band];
                double next = mode switch
                {
                    0 => previousFiltering[band] == 1 ? 0.6 : 0,
                    1 => previousFiltering[band] == 0 ? 0.6 : 0.75,
                    2 => 0.9,
                    3 => 0.98,
                    _ => throw new InvalidDataException("The SBR inverse filtering mode is invalid.")
                };
                double weight = next < chirp[band] ? 0.75 : 0.90625;
                next = next * weight + chirp[band] * (1 - weight);
                chirp[band] = next < 0.015625 ? 0 : Math.Min(next, 0.99609375);
                previousFiltering[band] = mode;
            }
        }

        private static void Predict(ReadOnlySpan<Complex> samples, int band, out Complex first, out Complex second)
        {
            Complex r01 = Complex.Zero;
            Complex r02 = Complex.Zero;
            Complex r12 = Complex.Zero;
            double r11 = 0;
            double r22 = 0;
            Complex older = samples[band];
            Complex previous = samples[32 + band];
            Complex product = AacComplex.Multiply(previous, Complex.Conjugate(older));
            double energy = older.Real * older.Real + older.Imaginary * older.Imaginary;
            for (int slot = 2; slot < 40; slot++)
            {
                Complex current = samples[slot * 32 + band];
                r12 += product;
                r22 += energy;
                product = AacComplex.Multiply(current, Complex.Conjugate(previous));
                energy = previous.Real * previous.Real + previous.Imaginary * previous.Imaginary;
                r01 += product;
                r02 += AacComplex.Multiply(current, Complex.Conjugate(older));
                r11 += energy;
                older = previous;
                previous = current;
            }
            Solve(r01, r02, r12, r11, r22, out first, out second);
        }

        private static void Solve(Complex r01, Complex r02, Complex r12, double r11, double r22, out Complex first, out Complex second)
        {
            double determinant = r11 * r22 - (r12.Real * r12.Real + r12.Imaginary * r12.Imaginary) / 1.000001;
            second = determinant == 0 ? Complex.Zero : (AacComplex.Multiply(r01, r12) - AacComplex.Scale(r02, r11)) / determinant;
            first = r11 == 0 ? Complex.Zero : -(r01 + AacComplex.Multiply(second, Complex.Conjugate(r12))) / r11;
            if (first.Real * first.Real + first.Imaginary * first.Imaginary >= 16 ||
                second.Real * second.Real + second.Imaginary * second.Imaginary >= 16)
            {
                first = second = Complex.Zero;
            }
        }
    }
}
