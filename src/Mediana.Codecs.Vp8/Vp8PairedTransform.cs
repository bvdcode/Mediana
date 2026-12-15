// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8PairedTransform
    {
        internal static void Quantize(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, Span<short> levels,
            Span<int> reconstructed, Span<int> lumaDc, int dc, int ac)
        {
            Vector256<float> acDivisor = Vector256.Create(2f * ac);
            Vector256<float> yDivisor = Vector256.Create(Vector128.Create(2f, 2f * ac, 2f * ac, 2f * ac));
            Vector256<float> uvDivisor = Vector256.Create(Vector128.Create(2f * Math.Min(dc, 132), 2f * ac, 2f * ac, 2f * ac));
            Vector256<int> acStep = Vector256.Create(ac);
            Vector256<int> uvStep = Vector256.Create(Vector128.Create(Math.Min(dc, 132), ac, ac, ac));
            ref byte input = ref MemoryMarshal.GetReference(source[..Vp8Residual.SampleCount]);
            ref byte predicted = ref MemoryMarshal.GetReference(prediction[..Vp8Residual.SampleCount]);
            ref short output = ref MemoryMarshal.GetReference(levels[..Vp8Residual.SampleCount]);
            ref int decoded = ref MemoryMarshal.GetReference(reconstructed[..Vp8Residual.SampleCount]);
            for (int index = 0; index < 24; index += 2)
            {
                int stride = index < 16 ? 16 : 8;
                int offset = Vp8Residual.Offset(index);
                Vector256<float> a = Residual(ref input, ref predicted, offset);
                Vector256<float> b = Residual(ref input, ref predicted, offset + stride);
                Vector256<float> c = Residual(ref input, ref predicted, offset + 2 * stride);
                Vector256<float> d = Residual(ref input, ref predicted, offset + 3 * stride);
                Transpose(ref a, ref b, ref c, ref d);
                Forward(ref a, ref b, ref c, ref d);
                Transpose(ref a, ref b, ref c, ref d);
                Forward(ref a, ref b, ref c, ref d);
                Vector256<int> first = Round(a / (index < 16 ? yDivisor : uvDivisor));
                if (index < 16)
                {
                    lumaDc[index] = first.GetElement(0);
                    lumaDc[index + 1] = first.GetElement(4);
                    first &= Vector256.Create(Vector128.Create(0, -1, -1, -1));
                }
                Vector256<int> second = Round(b / acDivisor);
                Vector256<int> third = Round(c / acDivisor);
                Vector256<int> fourth = Round(d / acDivisor);
                Vector256<short> top = Avx2.PackSignedSaturate(first, second);
                Vector256<short> bottom = Avx2.PackSignedSaturate(third, fourth);
                nuint start = (nuint)(index * 16);
                Avx2.Permute2x128(top, bottom, 0x20).StoreUnsafe(ref output, start);
                Avx2.Permute2x128(top, bottom, 0x31).StoreUnsafe(ref output, start + 16);
                Store(ref decoded, start, first * (index < 16 ? acStep : uvStep), second * acStep, third * acStep, fourth * acStep);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<float> Residual(ref byte input, ref byte prediction, int offset)
        {
            Vector128<byte> source = Vector128.CreateScalar(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref input, offset))).AsByte();
            Vector128<byte> predicted = Vector128.CreateScalar(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref prediction, offset))).AsByte();
            return Avx.ConvertToVector256Single(Avx2.ConvertToVector256Int32(source) - Avx2.ConvertToVector256Int32(predicted));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> Round(Vector256<float> value)
        {
            Vector256<float> nonzero = Vector256.GreaterThanOrEqual(Vector256.Abs(value), Vector256.Create(Vp8Residual.ZeroBin));
            return Avx.ConvertToVector256Int32WithTruncation(Vector256.Round(value, MidpointRounding.AwayFromZero) & nonzero);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Store(ref int destination, nuint start, Vector256<int> a, Vector256<int> b, Vector256<int> c, Vector256<int> d)
        {
            Avx2.Permute2x128(a, b, 0x20).StoreUnsafe(ref destination, start);
            Avx2.Permute2x128(c, d, 0x20).StoreUnsafe(ref destination, start + 8);
            Avx2.Permute2x128(a, b, 0x31).StoreUnsafe(ref destination, start + 16);
            Avx2.Permute2x128(c, d, 0x31).StoreUnsafe(ref destination, start + 24);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Transpose(ref Vector256<float> a, ref Vector256<float> b, ref Vector256<float> c, ref Vector256<float> d)
        {
            Vector256<float> abLow = Avx.UnpackLow(a, b);
            Vector256<float> abHigh = Avx.UnpackHigh(a, b);
            Vector256<float> cdLow = Avx.UnpackLow(c, d);
            Vector256<float> cdHigh = Avx.UnpackHigh(c, d);
            a = Avx.Shuffle(abLow, cdLow, 0x44);
            b = Avx.Shuffle(abLow, cdLow, 0xee);
            c = Avx.Shuffle(abHigh, cdHigh, 0x44);
            d = Avx.Shuffle(abHigh, cdHigh, 0xee);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Forward(ref Vector256<float> a, ref Vector256<float> b, ref Vector256<float> c, ref Vector256<float> d)
        {
            Vector256<float> outer = a + d;
            Vector256<float> inner = b + c;
            Vector256<float> outerDifference = a - d;
            Vector256<float> innerDifference = b - c;
            a = outer + inner;
            b = outerDifference * Vp8Transform.Cosine + innerDifference * Vp8Transform.Sine;
            c = outer - inner;
            d = outerDifference * Vp8Transform.Sine - innerDifference * Vp8Transform.Cosine;
        }
    }
}
