// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.G722
{
    internal class G722Subbands
    {
        private readonly G722Predictor lowBand = new(highBand: false);
        private readonly G722Predictor highBand = new(highBand: true);
        private readonly G722QuadratureFilter filter = new();

        public int Encode(short first, short second, bool narrowband)
        {
            if (narrowband)
            {
                return (3 << 6) | EncodeLow(first >> 1);
            }
            filter.Push(first, second, out int even, out int odd);
            int low = EncodeLow((odd + even) >> 14);
            int highDifference = Math.Clamp(((odd - even) >> 14) - highBand.Prediction, short.MinValue, short.MaxValue);
            int high = G722Quantization.EncodeHigh(highDifference, highBand.Scale);
            highBand.AdvanceHigh(high);
            return (high << 6) | low;
        }

        public void Decode(int code, int lowBits, ReadOnlySpan<short> lowQuantizer, bool narrowband,
            out short first, out short second)
        {
            int lowCode = code & ((1 << lowBits) - 1);
            int low = lowBand.Reconstruct(lowQuantizer[lowCode]);
            lowBand.AdvanceLow(lowCode >> (lowBits - 4));
            if (narrowband)
            {
                first = (short)(low * 2);
                second = 0;
                return;
            }
            int highCode = code >> lowBits;
            int high = highBand.Reconstruct(G722Quantization.High2[highCode]);
            highBand.AdvanceHigh(highCode);

            filter.Push(low + high, low - high, out int even, out int odd);
            first = (short)Math.Clamp(odd >> 11, short.MinValue, short.MaxValue);
            second = (short)Math.Clamp(even >> 11, short.MinValue, short.MaxValue);
        }

        private int EncodeLow(int input)
        {
            int difference = Math.Clamp(input - lowBand.Prediction, short.MinValue, short.MaxValue);
            int code = G722Quantization.EncodeLow(difference, lowBand.Scale);
            lowBand.AdvanceLow(code >> 2);
            return code;
        }

        public void Reset()
        {
            lowBand.Reset();
            highBand.Reset();
            filter.Reset();
        }
    }
}
