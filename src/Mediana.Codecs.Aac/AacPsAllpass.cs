// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Aac
{
    internal class AacPsAllpass
    {
        public const int MaximumBands = 50;
        private const int InputDelay = 2;
        private const int FirstDelay = 3;
        private const int SecondDelay = 4;
        private const int ThirdDelay = 5;
        public const int HistoryRows = InputDelay + FirstDelay + SecondDelay + ThirdDelay;

        private readonly Complex[] rotations;
        private readonly double[] gains;

        public AacPsAllpass(int stereoBands, int bands, int decayCutoff)
        {
            Bands = bands;
            ReadOnlySpan<double> delays = [0.39, 0.43, 0.75, 0.347];
            ReadOnlySpan<double> coefficients = [0.65143905753106, 0.56471812200776, 0.48954165955695];
            rotations = new Complex[bands * delays.Length];
            gains = new double[2 * bands * coefficients.Length];
            for (int band = 0; band < bands; band++)
            {
                double frequency = AacPsBandMapping.CenterFrequency(band, stereoBands);
                double decay = Math.Max(0, 1 - 0.05 * Math.Max(0, band - decayCutoff));
                for (int delay = 0; delay < delays.Length; delay++)
                {
                    (double sine, double cosine) = Math.SinCos(-Math.PI * delays[delay] * frequency);
                    rotations[delay * bands + band] = new Complex(cosine, sine);
                }
                for (int link = 0; link < coefficients.Length; link++)
                {
                    int index = 2 * (link * bands + band);
                    gains[index] = gains[index + 1] = coefficients[link] * decay;
                }
            }
        }

        public int Bands { get; }

        public void Process(ReadOnlySpan<Complex> input, Span<Complex> output, Span<Complex> state, int clock)
        {
            Span<Complex> delay = state.Slice(clock % InputDelay * Bands, Bands);
            Span<Complex> first = state.Slice((InputDelay + clock % FirstDelay) * Bands, Bands);
            Span<Complex> second = state.Slice((InputDelay + FirstDelay + clock % SecondDelay) * Bands, Bands);
            Span<Complex> third = state.Slice((InputDelay + FirstDelay + SecondDelay + clock % ThirdDelay) * Bands, Bands);
            if (Avx.IsSupported)
            {
                ProcessPairs(input, output, delay, first, second, third);
                return;
            }
            for (int band = 0; band < Bands; band++)
            {
                Complex value = AacComplex.Multiply(delay[band], rotations[band]);
                delay[band] = input[band];
                value = Filter(value, ref first[band], band);
                value = Filter(value, ref second[band], band + Bands);
                output[band] = Filter(value, ref third[band], band + 2 * Bands);
            }
        }

        private Complex Filter(Complex value, ref Complex state, int index)
        {
            double gain = gains[2 * index];
            Complex next = AacComplex.Multiply(state, rotations[Bands + index]) - AacComplex.Scale(value, gain);
            state = value + AacComplex.Scale(next, gain);
            return next;
        }

        private void ProcessPairs(ReadOnlySpan<Complex> input, Span<Complex> output, Span<Complex> delay,
            Span<Complex> first, Span<Complex> second, Span<Complex> third)
        {
            ReadOnlySpan<Vector256<double>> source = MemoryMarshal.Cast<Complex, Vector256<double>>(input);
            Span<Vector256<double>> target = MemoryMarshal.Cast<Complex, Vector256<double>>(output);
            Span<Vector256<double>> history = MemoryMarshal.Cast<Complex, Vector256<double>>(delay);
            Span<Vector256<double>> link1 = MemoryMarshal.Cast<Complex, Vector256<double>>(first);
            Span<Vector256<double>> link2 = MemoryMarshal.Cast<Complex, Vector256<double>>(second);
            Span<Vector256<double>> link3 = MemoryMarshal.Cast<Complex, Vector256<double>>(third);
            ReadOnlySpan<Vector256<double>> phase = MemoryMarshal.Cast<Complex, Vector256<double>>(rotations);
            ReadOnlySpan<Vector256<double>> gain = MemoryMarshal.Cast<double, Vector256<double>>(gains);
            int pairs = history.Length;
            for (int i = 0; i < pairs; i++)
            {
                Vector256<double> sample = AacFourier.RotateAvx(history[i], phase[i]);
                history[i] = source[i];
                sample = FilterPair(sample, ref link1[i], phase[pairs + i], gain[i]);
                sample = FilterPair(sample, ref link2[i], phase[2 * pairs + i], gain[pairs + i]);
                target[i] = FilterPair(sample, ref link3[i], phase[3 * pairs + i], gain[2 * pairs + i]);
            }
        }

        private static Vector256<double> FilterPair(Vector256<double> sample, ref Vector256<double> state,
            Vector256<double> rotation, Vector256<double> gain)
        {
            Vector256<double> next = AacFourier.RotateAvx(state, rotation) - sample * gain;
            state = sample + next * gain;
            return next;
        }
    }
}
