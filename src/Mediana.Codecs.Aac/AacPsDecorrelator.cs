// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Aac
{
    internal static class AacPsDecorrelator
    {
        private const int LongDelay = 14;
        private const int LongDelayBands = 12;
        private const int SingleSlotBands = 29;
        private const int DelaySamples = LongDelay * LongDelayBands + SingleSlotBands;
        public const int StateSamples = AacPsAllpass.MaximumBands * AacPsAllpass.HistoryRows + DelaySamples;
        private static readonly AacPsAllpass Narrow = new(20, 30, 10);
        private static readonly AacPsAllpass Wide = new(34, AacPsAllpass.MaximumBands, 32);

        private static AacPsAllpass Plan(int stereoBands) => stereoBands switch
        {
            20 => Narrow,
            34 => Wide,
            _ => throw new ArgumentOutOfRangeException(nameof(stereoBands))
        };

        public static void Process(ReadOnlySpan<Complex> input, Span<Complex> output, Span<Complex> state,
            Span<double> transients, int clock, int stereoBands)
        {
            ReadOnlySpan<sbyte> map = AacPsBandMapping.Parameters(stereoBands);
            AacPsAllpass plan = Plan(stereoBands);
            Span<double> power = stackalloc double[34];
            power.Clear();
            for (int band = 0; band < map.Length; band++)
            {
                int parameter = ParameterIndex(map[band]);
                Complex sample = input[band];
                power[parameter] += sample.Real * sample.Real + sample.Imaginary * sample.Imaginary;
            }
            for (int parameter = 0; parameter < stereoBands; parameter++)
            {
                double peak = Math.Max(power[parameter], transients[parameter] * 0.76592833836465);
                transients[parameter] = peak;
                double energy = transients[34 + parameter] += 0.25 * (power[parameter] - transients[34 + parameter]);
                double difference = transients[68 + parameter] += 0.25 * (peak - power[parameter] - transients[68 + parameter]);
                power[parameter] = 1.5 * difference > energy ? energy / (1.5 * difference) : 1;
            }
            plan.Process(input, output, state, clock);
            Span<Complex> delays = state[(plan.Bands * AacPsAllpass.HistoryRows)..];
            Span<Complex> current = delays.Slice(clock % LongDelay * LongDelayBands, LongDelayBands);
            current.CopyTo(output[plan.Bands..]);
            input.Slice(plan.Bands, LongDelayBands).CopyTo(current);
            int start = plan.Bands + LongDelayBands;
            Span<Complex> last = delays.Slice(LongDelayBands * LongDelay, SingleSlotBands);
            last.CopyTo(output[start..]);
            input.Slice(start, SingleSlotBands).CopyTo(last);
            for (int band = 0; band < map.Length; band++)
            {
                output[band] = AacComplex.Scale(output[band], power[ParameterIndex(map[band])]);
            }
        }

        public static void ClearUpperBands(Span<Complex> state, int firstBand, int stereoBands)
        {
            int bands = Plan(stereoBands).Bands;
            int allpassLength = bands * AacPsAllpass.HistoryRows;
            ClearRows(state[..allpassLength], bands, firstBand);
            ClearRows(state.Slice(allpassLength, LongDelayBands * LongDelay), LongDelayBands, firstBand - bands);
            ClearRows(state.Slice(allpassLength + LongDelayBands * LongDelay, SingleSlotBands),
                SingleSlotBands, firstBand - bands - LongDelayBands);
        }

        private static void ClearRows(Span<Complex> state, int stride, int first)
        {
            if (first <= 0)
            {
                state.Clear();
            }
            else if (first < stride)
            {
                for (int index = first; index < state.Length; index += stride)
                {
                    state.Slice(index, stride - first).Clear();
                }
            }
        }

        public static int ParameterIndex(int value) => value < 0 ? -value - 1 : value;
    }
}
