// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static class H264ForwardTransform8x8
    {
        private static readonly byte[] TransposedScan = CreateScan();
        private static readonly int[] Multipliers = CreateMultipliers();

        internal static int Analyze(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, int qp, Span<int> levels)
        {
            int pattern = 0;
            int shift = 16 + qp / 6;
            int rounding = (1 << shift) / 3;
            ReadOnlySpan<int> multipliers = Multipliers.AsSpan((qp % 6) * 64, 64);
            Span<short> transformed = stackalloc short[64];
            for (int block = 0; block < 4; block++)
            {
                int offset = (block >> 1) * 128 + (block & 1) * 8;
                Forward(source[offset..], prediction[offset..], transformed);
                bool vectorQuantization = Sse2.IsSupported;
                if (vectorQuantization)
                {
                    QuantizeInPlace(transformed, qp, shift, rounding);
                }
                Span<int> output = levels.Slice(block * 64, 64);
                int present = 0;
                for (int index = 0; index < output.Length; index++)
                {
                    int position = TransposedScan[index];
                    int value = transformed[position];
                    if (!vectorQuantization)
                    {
                        int magnitude = (Math.Abs(value) * multipliers[index] + rounding) >> shift;
                        value = value < 0 ? -magnitude : magnitude;
                    }
                    output[index] = value;
                    present |= value;
                }
                if (present != 0)
                {
                    pattern |= 1 << block;
                }
            }
            return pattern;
        }

        private static void Forward(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, Span<short> transposed)
        {
            Vector128<short> a = Difference(source, prediction, 0);
            Vector128<short> b = Difference(source, prediction, 16);
            Vector128<short> c = Difference(source, prediction, 32);
            Vector128<short> d = Difference(source, prediction, 48);
            Vector128<short> e = Difference(source, prediction, 64);
            Vector128<short> f = Difference(source, prediction, 80);
            Vector128<short> g = Difference(source, prediction, 96);
            Vector128<short> h = Difference(source, prediction, 112);
            Project(ref a, ref b, ref c, ref d, ref e, ref f, ref g, ref h);
            Transpose(ref a, ref b, ref c, ref d, ref e, ref f, ref g, ref h);
            Project(ref a, ref b, ref c, ref d, ref e, ref f, ref g, ref h);
            ref short output = ref MemoryMarshal.GetReference(transposed);
            a.StoreUnsafe(ref output);
            b.StoreUnsafe(ref output, 8);
            c.StoreUnsafe(ref output, 16);
            d.StoreUnsafe(ref output, 24);
            e.StoreUnsafe(ref output, 32);
            f.StoreUnsafe(ref output, 40);
            g.StoreUnsafe(ref output, 48);
            h.StoreUnsafe(ref output, 56);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> Difference(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, nuint offset)
        {
            Vector64<byte> a = Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(source), offset);
            Vector64<byte> b = Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(prediction), offset);
            return Vector128.WidenLower(a.ToVector128()).AsInt16() - Vector128.WidenLower(b.ToVector128()).AsInt16();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Project(ref Vector128<short> a, ref Vector128<short> b, ref Vector128<short> c,
            ref Vector128<short> d, ref Vector128<short> e, ref Vector128<short> f, ref Vector128<short> g, ref Vector128<short> h)
        {
            Vector128<short> sym0 = a + h;
            Vector128<short> sym1 = b + g;
            Vector128<short> sym2 = c + f;
            Vector128<short> sym3 = d + e;
            Vector128<short> anti0 = a - h;
            Vector128<short> anti1 = b - g;
            Vector128<short> anti2 = c - f;
            Vector128<short> anti3 = d - e;
            Vector128<short> outer = sym0 - sym3;
            Vector128<short> inner = sym1 - sym2;

            a = (sym0 + sym1) + (sym2 + sym3);
            c = outer + (inner >> 1);
            e = (sym0 + sym3) - (sym1 + sym2);
            g = (outer >> 1) - inner;

            Vector128<short> u = anti0 + (anti0 >> 1) + anti1 + anti2;
            Vector128<short> v = anti0 - anti2 - (anti2 >> 1) - anti3;
            Vector128<short> w = anti0 - anti1 - (anti1 >> 1) + anti3;
            Vector128<short> z = anti1 - anti2 + anti3 + (anti3 >> 1);
            b = u + (z >> 2);
            d = v + (w >> 2);
            f = w - (v >> 2);
            h = (u >> 2) - z;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Transpose(ref Vector128<short> a, ref Vector128<short> b, ref Vector128<short> c,
            ref Vector128<short> d, ref Vector128<short> e, ref Vector128<short> f, ref Vector128<short> g, ref Vector128<short> h)
        {
            if (!Sse2.IsSupported)
            {
                Span<Vector128<short>> input = [a, b, c, d, e, f, g, h];
                Span<short> transposed = stackalloc short[64];
                for (int y = 0; y < 8; y++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        transposed[x * 8 + y] = input[y].GetElement(x);
                    }
                }
                ReadOnlySpan<Vector128<short>> rows = MemoryMarshal.Cast<short, Vector128<short>>(transposed);
                a = rows[0];
                b = rows[1];
                c = rows[2];
                d = rows[3];
                e = rows[4];
                f = rows[5];
                g = rows[6];
                h = rows[7];
                return;
            }

            Vector128<int> ab0 = Sse2.UnpackLow(a, b).AsInt32();
            Vector128<int> ab1 = Sse2.UnpackHigh(a, b).AsInt32();
            Vector128<int> cd0 = Sse2.UnpackLow(c, d).AsInt32();
            Vector128<int> cd1 = Sse2.UnpackHigh(c, d).AsInt32();
            Vector128<int> ef0 = Sse2.UnpackLow(e, f).AsInt32();
            Vector128<int> ef1 = Sse2.UnpackHigh(e, f).AsInt32();
            Vector128<int> gh0 = Sse2.UnpackLow(g, h).AsInt32();
            Vector128<int> gh1 = Sse2.UnpackHigh(g, h).AsInt32();

            Pair(ab0, cd0, ef0, gh0, out a, out b, out c, out d);
            Pair(ab1, cd1, ef1, gh1, out e, out f, out g, out h);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Pair(Vector128<int> ab, Vector128<int> cd, Vector128<int> ef, Vector128<int> gh,
            out Vector128<short> a, out Vector128<short> b, out Vector128<short> c, out Vector128<short> d)
        {
            Vector128<long> low = Sse2.UnpackLow(ab, cd).AsInt64();
            Vector128<long> high = Sse2.UnpackHigh(ab, cd).AsInt64();
            Vector128<long> bottomLow = Sse2.UnpackLow(ef, gh).AsInt64();
            Vector128<long> bottomHigh = Sse2.UnpackHigh(ef, gh).AsInt64();
            a = Sse2.UnpackLow(low, bottomLow).AsInt16();
            b = Sse2.UnpackHigh(low, bottomLow).AsInt16();
            c = Sse2.UnpackLow(high, bottomHigh).AsInt16();
            d = Sse2.UnpackHigh(high, bottomHigh).AsInt16();
        }

        private static readonly ushort[] RasterMultipliers = CreateRasterMultipliers();

        private static ushort[] CreateRasterMultipliers()
        {
            ushort[] multipliers = new ushort[Multipliers.Length];
            for (int row = 0; row < 6; row++)
            {
                for (int i = 0; i < 64; i++)
                {
                    multipliers[row * 64 + TransposedScan[i]] = (ushort)Multipliers[row * 64 + i];
                }
            }
            return multipliers;
        }

        private static void QuantizeInPlace(Span<short> values, int qp, int shift, int rounding)
        {
            ReadOnlySpan<ushort> factors = RasterMultipliers.AsSpan((qp % 6) * 64, 64);
            ref short output = ref MemoryMarshal.GetReference(values);
            ref ushort factor = ref MemoryMarshal.GetReference(factors);
            Vector128<uint> bias = Vector128.Create((uint)rounding);
            for (nuint offset = 0; offset < 64; offset += 8)
            {
                Vector128<short> value = Vector128.LoadUnsafe(ref output, offset);
                Vector128<ushort> scale = Vector128.LoadUnsafe(ref factor, offset);
                Vector128<ushort> magnitude = Vector128.Abs(value).AsUInt16();
                Vector128<ushort> low = Sse2.MultiplyLow(magnitude, scale);
                Vector128<ushort> high = Sse2.MultiplyHigh(magnitude, scale);
                Vector128<uint> first = (Sse2.UnpackLow(low, high).AsUInt32() + bias) >> shift;
                Vector128<uint> second = (Sse2.UnpackHigh(low, high).AsUInt32() + bias) >> shift;
                Vector128<short> level = Sse2.PackSignedSaturate(first.AsInt32(), second.AsInt32());
                Vector128<short> sign = value >> 15;
                ((level ^ sign) - sign).StoreUnsafe(ref output, offset);
            }
        }

        private static byte[] CreateScan()
        {
            byte[] scan = new byte[64];
            ReadOnlySpan<int> raster = H264CoefficientScans.EightByEight(false);
            for (int index = 0; index < scan.Length; index++)
            {
                int position = raster[index];
                scan[index] = (byte)((position % 8) * 8 + position / 8);
            }
            return scan;
        }

        private static int[] CreateMultipliers()
        {
            // The forward/inverse basis inner products are 8, 289/32 and 5 by frequency class.
            ReadOnlySpan<int> norm32 = [256, 289, 160, 289];
            ReadOnlySpan<int> category = [0, 3, 4, 3, 3, 1, 5, 1, 4, 5, 2, 5, 3, 1, 5, 1];
            int[] result = new int[6 * 64];
            for (int remainder = 0; remainder < 6; remainder++)
            {
                for (int index = 0; index < 64; index++)
                {
                    int x = TransposedScan[index] / 8 % 4;
                    int y = TransposedScan[index] % 4;
                    int scale = H264InverseTransform8x8.Scales[remainder * 6 + category[y * 4 + x]];
                    int norm = scale * norm32[x] * norm32[y];
                    result[remainder * 64 + index] = (int)(((1L << 34) + norm / 2) / norm);
                }
            }
            return result;
        }
    }
}
