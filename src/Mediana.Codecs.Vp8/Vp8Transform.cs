// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8Transform
    {
        internal const float Cosine = 1.306562965f;
        internal const float Sine = 0.541196100f;

        internal static void Quantize(ReadOnlySpan<byte> source, int offset, int stride, ReadOnlySpan<byte> prediction,
            int dc, int ac, Span<short> quantized, Span<int> dequantized, float zeroBin = 0.5f)
        {
            Span<float> horizontal = stackalloc float[16];
            Span<float> transformed = stackalloc float[16];
            for (int row = 0; row < 4; row++)
            {
                int input = offset + row * stride;
                int output = row * 4;
                float a = source[input] - prediction[output];
                float b = source[input + 1] - prediction[output + 1];
                float c = source[input + 2] - prediction[output + 2];
                float d = source[input + 3] - prediction[output + 3];
                Forward(a, b, c, d, horizontal, output, 1);
            }
            for (int column = 0; column < 4; column++)
            {
                Forward(horizontal[column], horizontal[column + 4], horizontal[column + 8], horizontal[column + 12], transformed, column, 4);
            }
            for (int index = 0; index < 16; index++)
            {
                int step = index == 0 ? dc : ac;
                float scaled = transformed[index] / (2 * step);
                int value = MathF.Abs(scaled) < zeroBin ? 0 : (int)MathF.Round(scaled, MidpointRounding.AwayFromZero);
                quantized[index] = checked((short)value);
                dequantized[index] = value * step;
            }
        }

        internal static void Reconstruct(ReadOnlySpan<int> coefficients, ReadOnlySpan<byte> prediction, Span<byte> destination, int offset, int stride)
        {
            if (coefficients[1..16].IndexOfAnyExcept(0) < 0)
            {
                ReconstructDc(coefficients[0], prediction, destination, offset, stride);
                return;
            }
            Span<int> vertical = stackalloc int[16];
            Span<int> residual = stackalloc int[16];
            for (int column = 0; column < 4; column++)
            {
                Inverse(coefficients[column], coefficients[column + 4], coefficients[column + 8], coefficients[column + 12], vertical, column, 4);
            }
            for (int row = 0; row < 4; row++)
            {
                int start = row * 4;
                Inverse(vertical[start], vertical[start + 1], vertical[start + 2], vertical[start + 3], residual, start, 1);
                for (int column = 0; column < 4; column++)
                {
                    int index = start + column;
                    destination[offset + row * stride + column] = (byte)Math.Clamp(prediction[index] + ((residual[index] + 4) >> 3), 0, 255);
                }
            }
        }

        internal static void ReconstructDc(int coefficient, ReadOnlySpan<byte> prediction, Span<byte> destination, int offset, int stride)
        {
            int dc = (coefficient + 4) >> 3;
            for (int row = 0; row < 4; row++)
            {
                Span<byte> target = destination.Slice(offset + row * stride, 4);
                ReadOnlySpan<byte> source = prediction.Slice(row * 4, 4);
                if (dc == 0)
                {
                    source.CopyTo(target);
                }
                else
                {
                    for (int column = 0; column < 4; column++)
                    {
                        target[column] = (byte)Math.Clamp(source[column] + dc, 0, 255);
                    }
                }
            }
        }

        private static void Forward(float a, float b, float c, float d, Span<float> destination, int offset, int stride)
        {
            float sumOuter = a + d;
            float sumInner = b + c;
            float differenceOuter = a - d;
            float differenceInner = b - c;
            destination[offset] = sumOuter + sumInner;
            destination[offset + stride] = differenceOuter * Cosine + differenceInner * Sine;
            destination[offset + 2 * stride] = sumOuter - sumInner;
            destination[offset + 3 * stride] = differenceOuter * Sine - differenceInner * Cosine;
        }

        private static void Inverse(int dc, int low, int middle, int high, Span<int> destination, int offset, int stride)
        {
            int evenSum = dc + middle;
            int evenDifference = dc - middle;
            int oddDifference = ((low * 35468) >> 16) - high - ((high * 20091) >> 16);
            int oddSum = low + ((low * 20091) >> 16) + ((high * 35468) >> 16);
            destination[offset] = evenSum + oddSum;
            destination[offset + stride] = evenDifference + oddDifference;
            destination[offset + 2 * stride] = evenDifference - oddDifference;
            destination[offset + 3 * stride] = evenSum - oddSum;
        }

        internal static void InverseWalsh(ReadOnlySpan<int> input, Span<int> output)
        {
            Walsh(input, output);
            for (int index = 0; index < 16; index++)
            {
                output[index] = (output[index] + 3) >> 3;
            }
        }

        internal static void QuantizeWalsh(Span<int> dc, int stepDc, int stepAc, Span<short> coefficients)
        {
            Span<int> values = stackalloc int[16];
            Walsh(dc, values);
            for (int index = 0; index < 16; index++)
            {
                int step = index == 0 ? stepDc : stepAc;
                int level = (values[index] + Math.Sign(values[index]) * step) / (2 * step);
                coefficients[index] = (short)level;
                values[index] = level * step;
            }
            InverseWalsh(values, dc);
        }

        private static void Walsh(ReadOnlySpan<int> input, Span<int> output)
        {
            Span<int> temporary = stackalloc int[16];
            for (int x = 0; x < 4; x++)
            {
                int a = input[x] + input[x + 12], b = input[x + 4] + input[x + 8], c = input[x + 4] - input[x + 8], d = input[x] - input[x + 12];
                temporary[x] = a + b; temporary[x + 4] = c + d; temporary[x + 8] = a - b; temporary[x + 12] = d - c;
            }
            for (int y = 0; y < 4; y++)
            {
                int offset = y * 4, a = temporary[offset] + temporary[offset + 3], b = temporary[offset + 1] + temporary[offset + 2];
                int c = temporary[offset + 1] - temporary[offset + 2], d = temporary[offset] - temporary[offset + 3];
                output[offset] = (a + b); output[offset + 1] = (c + d);
                output[offset + 2] = (a - b); output[offset + 3] = (d - c);
            }
        }
    }
}
