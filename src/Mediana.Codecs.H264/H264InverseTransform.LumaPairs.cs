// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264InverseTransform
    {
        internal static bool TryReconstructFramePair(ReadOnlySpan<int> levels, int qp, ReadOnlySpan<byte> prediction,
            int predictionStride, Span<byte> pixels, int stride)
        {
            if (!levels[1..16].ContainsAnyExcept(0) || !levels[17..].ContainsAnyExcept(0) ||
                levels.ContainsAnyExceptInRange(-16384, 16384))
            {
                return false;
            }
            ref int input = ref MemoryMarshal.GetReference(levels);
            Vector256<int> scan0 = LoadPair(ref input, 0);
            Vector256<int> scan1 = LoadPair(ref input, 4);
            Vector256<int> scan2 = LoadPair(ref input, 8);
            Vector256<int> scan3 = LoadPair(ref input, 12);
            Vector256<int> a = Avx2.Blend(Avx2.Shuffle(scan0, 0x38), Avx2.Shuffle(scan2, 0x40), 0x88);
            Vector256<int> b = Avx2.Blend(Avx2.Shuffle(scan0, 0x01), Avx2.Shuffle(scan1, 0x00), 0x22);
            b = Avx2.Blend(b, Avx2.Shuffle(scan2, 0x80), 0xcc);
            Vector256<int> c = Avx2.Blend(Avx2.Shuffle(scan1, 0x0d), Avx2.Shuffle(scan2, 0x30), 0x44);
            c = Avx2.Blend(c, Avx2.Shuffle(scan3, 0x80), 0x88);
            Vector256<int> d = Avx2.Blend(Avx2.Shuffle(scan1, 0x02), Avx2.Shuffle(scan3, 0xd0), 0xee);
            int index = qp % 6;
            int shift = qp / 6;
            int even = ScaleEven[index] << shift;
            int mixed = ScaleMixed[index] << shift;
            int odd = ScaleOdd[index] << shift;
            Vector256<int> evenScale = Vector256.Create(Vector128.Create(even, mixed, even, mixed));
            Vector256<int> oddScale = Vector256.Create(Vector128.Create(mixed, odd, mixed, odd));
            a *= evenScale;
            c *= evenScale;
            b *= oddScale;
            d *= oddScale;
            InversePairButterfly(ref a, ref b, ref c, ref d);
            TransposePair(ref a, ref b, ref c, ref d);
            InversePairButterfly(ref a, ref b, ref c, ref d);
            WritePairRow(a, prediction, pixels);
            WritePairRow(b, prediction[predictionStride..], pixels[stride..]);
            WritePairRow(c, prediction[(2 * predictionStride)..], pixels[(2 * stride)..]);
            WritePairRow(d, prediction[(3 * predictionStride)..], pixels[(3 * stride)..]);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> LoadPair(ref int input, nuint index) =>
            Vector256.Create(Vector128.LoadUnsafe(ref input, index), Vector128.LoadUnsafe(ref input, index + 16));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void InversePairButterfly(ref Vector256<int> a, ref Vector256<int> b, ref Vector256<int> c, ref Vector256<int> d)
        {
            Vector256<int> evenSum = a + c;
            Vector256<int> evenDifference = a - c;
            Vector256<int> oddDifference = (b >> 1) - d;
            Vector256<int> oddSum = b + (d >> 1);
            a = evenSum + oddSum;
            b = evenDifference + oddDifference;
            c = evenDifference - oddDifference;
            d = evenSum - oddSum;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TransposePair(ref Vector256<int> a, ref Vector256<int> b, ref Vector256<int> c, ref Vector256<int> d)
        {
            Vector256<long> aLow = Avx2.UnpackLow(a, b).AsInt64();
            Vector256<long> aHigh = Avx2.UnpackHigh(a, b).AsInt64();
            Vector256<long> bLow = Avx2.UnpackLow(c, d).AsInt64();
            Vector256<long> bHigh = Avx2.UnpackHigh(c, d).AsInt64();
            a = Avx2.UnpackLow(aLow, bLow).AsInt32();
            b = Avx2.UnpackHigh(aLow, bLow).AsInt32();
            c = Avx2.UnpackLow(aHigh, bHigh).AsInt32();
            d = Avx2.UnpackHigh(aHigh, bHigh).AsInt32();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WritePairRow(Vector256<int> values, ReadOnlySpan<byte> prediction, Span<byte> pixels)
        {
            values = (values + Vector256.Create(32)) >> 6;
            H264SampleReconstruction.Write8Row(prediction, values.GetLower(), values.GetUpper(), pixels);
        }
    }
}
