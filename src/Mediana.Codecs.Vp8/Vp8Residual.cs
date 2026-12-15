// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8Residual
    {
        // A wider zero bin discourages isolated ±1 tokens in low-energy residuals.
        internal const float ZeroBin = 0.75f;
        internal const int SampleCount = 16 * 16 + 2 * 8 * 8;
        internal const int LevelCount = 16 + SampleCount;

        internal static bool Reconstruct(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, Span<byte> output,
            Span<short> levels, int dc, int ac)
        {
            Span<int> reconstructed = stackalloc int[SampleCount];
            Span<int> lumaDc = stackalloc int[16];
            Span<byte> block = stackalloc byte[16];
            if (Avx2.IsSupported)
            {
                Vp8PairedTransform.Quantize(source, prediction, levels[16..], reconstructed, lumaDc, dc, ac);
            }
            else
            {
                Quantize(source, prediction, levels[16..], reconstructed, lumaDc, dc, ac);
            }
            Vp8Transform.QuantizeWalsh(lumaDc, dc * 2, Math.Max(8, ac * 155 / 100), levels[..16]);
            if (levels.IndexOfAnyExcept((short)0) < 0)
            {
                prediction.CopyTo(output);
                return false;
            }
            for (int index = 0; index < 24; index++)
            {
                int stride = index < 16 ? 16 : 8;
                int offset = Offset(index);
                Span<int> coefficients = reconstructed.Slice(index * 16, 16);
                if (index < 16)
                {
                    coefficients[0] = lumaDc[index];
                }
                Gather(prediction[offset..], stride, block);
                Vp8Transform.Reconstruct(coefficients, block, output, offset, stride);
            }
            return true;
        }

        internal static void Quantize(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, Span<short> levels,
            Span<int> reconstructed, Span<int> lumaDc, int dc, int ac)
        {
            Span<byte> block = stackalloc byte[16];
            for (int index = 0; index < 24; index++)
            {
                int stride = index < 16 ? 16 : 8;
                int offset = Offset(index);
                Gather(prediction[offset..], stride, block);
                Span<short> quantized = levels.Slice(index * 16, 16);
                Span<int> coefficients = reconstructed.Slice(index * 16, 16);
                Vp8Transform.Quantize(source, offset, stride, block, index < 16 ? 1 : Math.Min(dc, 132), ac, quantized, coefficients, ZeroBin);
                if (index < 16)
                {
                    lumaDc[index] = coefficients[0];
                    quantized[0] = 0;
                    coefficients[0] = 0;
                }
            }
        }

        internal static int Offset(int index) => index < 16
            ? (index >> 2) * 64 + (index & 3) * 4
            : 256 + ((index - 16) >> 1) * 32 + (index & 1) * 4;

        private static void Gather(ReadOnlySpan<byte> plane, int stride, Span<byte> block)
        {
            for (int line = 0; line < 4; line++)
            {
                plane.Slice(line * stride, 4).CopyTo(block[(line * 4)..]);
            }
        }

        internal static void Write(Vp8BooleanWriter tokens, ReadOnlySpan<short> levels, Span<byte> above, Span<byte> left)
        {
            Emit(tokens, levels[..16], 1, ref above[8], ref left[8]);
            for (int index = 0; index < 16; index++)
            {
                Emit(tokens, levels.Slice(16 + index * 16, 16), 0, ref above[index & 3], ref left[index >> 2]);
            }
            for (int index = 0; index < 8; index++)
            {
                int start = index < 4 ? 4 : 6;
                Emit(tokens, levels.Slice(272 + index * 16, 16), 2, ref above[start + (index & 1)], ref left[start + ((index >> 1) & 1)]);
            }
        }

        private static void Emit(Vp8BooleanWriter tokens, ReadOnlySpan<short> levels, int type, ref byte above, ref byte left)
        {
            bool nonzero = Vp8CoefficientWriter.Write(tokens, levels, type, above + left);
            above = left = nonzero ? (byte)1 : (byte)0;
        }
    }
}
