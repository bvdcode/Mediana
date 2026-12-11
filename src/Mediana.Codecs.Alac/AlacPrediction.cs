// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Alac
{
    internal static class AlacPrediction
    {
        public static void Restore(Span<int> samples, Span<short> coefficients, int precision, int shift, CancellationToken token)
        {
            int order = coefficients.Length;
            if (order == 0)
            {
                return;
            }
            if (order == 31)
            {
                for (int i = 1; i < samples.Length; i++)
                {
                    samples[i] = Wrap(unchecked(samples[i] + samples[i - 1]), precision);
                }
                return;
            }
            if (order >= samples.Length || shift == 0)
            {
                throw new InvalidDataException("The ALAC predictor order or quantization is invalid.");
            }
            for (int i = 1; i <= order; i++)
            {
                samples[i] = Wrap(unchecked(samples[i] + samples[i - 1]), precision);
            }
            for (int i = order + 1; i < samples.Length; i++)
            {
                if ((i & 255) == 0)
                {
                    token.ThrowIfCancellationRequested();
                }
                int baseline = samples[i - order - 1];
                int error = samples[i];
                samples[i] = Wrap(unchecked(error + Predict(samples, i, coefficients, baseline, shift)), precision);
                Adapt(samples, i, coefficients, baseline, shift, error);
            }
        }

        internal static void Subtract(ReadOnlySpan<int> samples, Span<int> residual, Span<short> coefficients,
            int precision, int shift, CancellationToken token)
        {
            if (coefficients.IsEmpty)
            {
                samples.CopyTo(residual);
                return;
            }
            int order = coefficients.Length;
            residual[0] = samples[0];
            for (int i = 1; i <= order; i++)
            {
                residual[i] = Wrap(unchecked(samples[i] - samples[i - 1]), precision);
            }
            for (int i = order + 1; i < samples.Length; i++)
            {
                if ((i & 255) == 0) { token.ThrowIfCancellationRequested(); }
                int baseline = samples[i - order - 1];
                int error = Wrap(unchecked(samples[i] - Predict(samples, i, coefficients, baseline, shift)), precision);
                residual[i] = error;
                Adapt(samples, i, coefficients, baseline, shift, error);
            }
        }

        private static int Predict(ReadOnlySpan<int> samples, int index, ReadOnlySpan<short> coefficients, int baseline, int shift)
        {
            int sum = 1 << (shift - 1);
            for (int j = 0; j < coefficients.Length; j++)
            {
                sum = unchecked(sum + (samples[index - j - 1] - baseline) * coefficients[j]);
            }
            return unchecked(baseline + (sum >> shift));
        }

        private static void Adapt(ReadOnlySpan<int> samples, int index, Span<short> coefficients, int baseline, int shift, int error)
        {
            int direction = Math.Sign(error);
            for (int j = coefficients.Length - 1; j >= 0 && direction != 0 && Math.Sign(error) == direction; j--)
            {
                int difference = unchecked(baseline - samples[index - j - 1]);
                int adjustment = Math.Sign(difference) * direction;
                coefficients[j] = unchecked((short)(coefficients[j] - adjustment));
                error = unchecked(error - (coefficients.Length - j) * ((adjustment * difference) >> shift));
            }
        }

        private static int Wrap(int value, int precision) => (value << (32 - precision)) >> (32 - precision);
    }
}
