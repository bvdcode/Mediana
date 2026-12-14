// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264DeblockingVector
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static H264DeblockingSamples ReadVertical(ReadOnlySpan<short> pixels, int position, int stride)
        {
            int left = position - 4;
            ReadOnlySpan<short> block = pixels.Slice(left, checked(7 * stride + 8));
            H264DeblockingSamples rows = ReadHorizontal(block, 4 * stride, stride, chroma: false);
            return Transpose(rows);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void WriteVertical(Span<short> pixels, int position, int stride, H264DeblockingSamples samples, int maximum)
        {
            Vector128<short> upper = Vector128.Create((short)maximum);
            samples.P0 = Vector128.Clamp(samples.P0, Vector128<short>.Zero, upper);
            samples.Q0 = Vector128.Clamp(samples.Q0, Vector128<short>.Zero, upper);
            H264DeblockingSamples rows = Transpose(samples);
            ref short start = ref MemoryMarshal.GetReference(pixels.Slice(position - 4, checked(7 * stride + 8)));
            rows.P3.StoreUnsafe(ref start);
            rows.P2.StoreUnsafe(ref start, (nuint)stride);
            rows.P1.StoreUnsafe(ref start, (nuint)(2 * stride));
            rows.P0.StoreUnsafe(ref start, (nuint)(3 * stride));
            rows.Q0.StoreUnsafe(ref start, (nuint)(4 * stride));
            rows.Q1.StoreUnsafe(ref start, (nuint)(5 * stride));
            rows.Q2.StoreUnsafe(ref start, (nuint)(6 * stride));
            rows.Q3.StoreUnsafe(ref start, (nuint)(7 * stride));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static H264DeblockingSamples Transpose(in H264DeblockingSamples rows)
        {
            Vector128<int> a = Sse2.UnpackLow(rows.P3, rows.P2).AsInt32();
            Vector128<int> b = Sse2.UnpackHigh(rows.P3, rows.P2).AsInt32();
            Vector128<int> c = Sse2.UnpackLow(rows.P1, rows.P0).AsInt32();
            Vector128<int> d = Sse2.UnpackHigh(rows.P1, rows.P0).AsInt32();
            Vector128<int> e = Sse2.UnpackLow(rows.Q0, rows.Q1).AsInt32();
            Vector128<int> f = Sse2.UnpackHigh(rows.Q0, rows.Q1).AsInt32();
            Vector128<int> g = Sse2.UnpackLow(rows.Q2, rows.Q3).AsInt32();
            Vector128<int> h = Sse2.UnpackHigh(rows.Q2, rows.Q3).AsInt32();
            Vector128<long> top01 = Sse2.UnpackLow(a, c).AsInt64();
            Vector128<long> top23 = Sse2.UnpackHigh(a, c).AsInt64();
            Vector128<long> top45 = Sse2.UnpackLow(b, d).AsInt64();
            Vector128<long> top67 = Sse2.UnpackHigh(b, d).AsInt64();
            Vector128<long> bottom01 = Sse2.UnpackLow(e, g).AsInt64();
            Vector128<long> bottom23 = Sse2.UnpackHigh(e, g).AsInt64();
            Vector128<long> bottom45 = Sse2.UnpackLow(f, h).AsInt64();
            Vector128<long> bottom67 = Sse2.UnpackHigh(f, h).AsInt64();
            return new()
            {
                P3 = Sse2.UnpackLow(top01, bottom01).AsInt16(),
                P2 = Sse2.UnpackHigh(top01, bottom01).AsInt16(),
                P1 = Sse2.UnpackLow(top23, bottom23).AsInt16(),
                P0 = Sse2.UnpackHigh(top23, bottom23).AsInt16(),
                Q0 = Sse2.UnpackLow(top45, bottom45).AsInt16(),
                Q1 = Sse2.UnpackHigh(top45, bottom45).AsInt16(),
                Q2 = Sse2.UnpackLow(top67, bottom67).AsInt16(),
                Q3 = Sse2.UnpackHigh(top67, bottom67).AsInt16()
            };
        }
    }
}
