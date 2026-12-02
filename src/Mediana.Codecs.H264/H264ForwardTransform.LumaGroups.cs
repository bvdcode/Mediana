// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264ForwardTransform
    {
        internal static bool CanQuantizeLumaGroup(int qp) => Avx2.IsSupported && qp >= 6;

        internal static bool QuantizeLumaGroup(ReadOnlySpan<byte> source, int sourceStride,
            ReadOnlySpan<byte> prediction, int predictionStride, int qp, Span<int> levels)
        {
            if (qp is < 6 or > 51 || levels.Length != 64 || sourceStride < 8 || predictionStride < 8 ||
                source.Length < 7L * sourceStride + 8 || prediction.Length < 7L * predictionStride + 8)
            {
                throw new ArgumentException("The forward H.264 luma group configuration is invalid.");
            }
            int sourceLower = 4 * sourceStride;
            int predictionLower = 4 * predictionStride;
            Vector256<short> first = Vector256.Create(ReadPairRow(source, 0, prediction, 0),
                ReadPairRow(source, sourceLower, prediction, predictionLower));
            Vector256<short> second = Vector256.Create(ReadPairRow(source, sourceStride, prediction, predictionStride),
                ReadPairRow(source, sourceLower + sourceStride, prediction, predictionLower + predictionStride));
            Vector256<short> third = Vector256.Create(ReadPairRow(source, 2 * sourceStride, prediction, 2 * predictionStride),
                ReadPairRow(source, sourceLower + 2 * sourceStride, prediction, predictionLower + 2 * predictionStride));
            Vector256<short> fourth = Vector256.Create(ReadPairRow(source, 3 * sourceStride, prediction, 3 * predictionStride),
                ReadPairRow(source, sourceLower + 3 * sourceStride, prediction, predictionLower + 3 * predictionStride));
            Vector256<short> maximum = Vector256.Max(Vector256.Max(Vector256.Abs(first), Vector256.Abs(second)),
                Vector256.Max(Vector256.Abs(third), Vector256.Abs(fourth)));
            if (!Vector256.GreaterThanAny(maximum, Vector256.Create((short)ZeroPairBounds[qp])))
            {
                levels.Clear();
                return false;
            }

            TransformGroup(ref first, ref second, ref third, ref fourth);
            TransposeGroup(ref first, ref second, ref third, ref fourth);
            TransformGroup(ref first, ref second, ref third, ref fourth);
            int index = qp % 6;
            int shift = 15 + qp / 6;
            int rounding = (1 << shift) / 3;
            Vector256<ushort> even = AlternatingScale(Even[index], Mixed[index]);
            Vector256<ushort> odd = AlternatingScale(Mixed[index], Odd[index]);
            // The final shift is at least 16, so only the carry affects the upper product half.
            Vector128<ushort> shiftCount = Vector128.CreateScalar((ushort)(shift - 16));
            Vector256<ushort> roundingHigh = Vector256.Create((ushort)(rounding >> 16));
            Vector256<short> carryLimit = Vector256.Create(unchecked((short)(~rounding ^ 0x8000)));
            first = QuantizeGroupColumn(first, even, roundingHigh, carryLimit, shiftCount);
            second = QuantizeGroupColumn(second, odd, roundingHigh, carryLimit, shiftCount);
            third = QuantizeGroupColumn(third, even, roundingHigh, carryLimit, shiftCount);
            fourth = QuantizeGroupColumn(fourth, odd, roundingHigh, carryLimit, shiftCount);

            if (Vector256.EqualsAll(first | second | third | fourth, Vector256<short>.Zero))
            {
                levels.Clear();
                return false;
            }
            WriteGroupPair(first.GetLower(), second.GetLower(), third.GetLower(), fourth.GetLower(), levels[..32]);
            WriteGroupPair(first.GetUpper(), second.GetUpper(), third.GetUpper(), fourth.GetUpper(), levels[32..]);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<ushort> AlternatingScale(int a, int b) =>
            Vector256.Create((uint)(a | (b << 16))).AsUInt16();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TransformGroup(ref Vector256<short> first, ref Vector256<short> second,
            ref Vector256<short> third, ref Vector256<short> fourth)
        {
            Vector256<short> outerSum = first + fourth;
            Vector256<short> innerSum = second + third;
            Vector256<short> innerDifference = second - third;
            Vector256<short> outerDifference = first - fourth;
            first = outerSum + innerSum;
            second = Vector256.ShiftLeft(outerDifference, 1) + innerDifference;
            third = outerSum - innerSum;
            fourth = outerDifference - Vector256.ShiftLeft(innerDifference, 1);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TransposeGroup(ref Vector256<short> first, ref Vector256<short> second,
            ref Vector256<short> third, ref Vector256<short> fourth)
        {
            Vector256<short> a = Avx2.UnpackLow(first, second);
            Vector256<short> b = Avx2.UnpackLow(third, fourth);
            Vector256<short> c = Avx2.UnpackHigh(first, second);
            Vector256<short> d = Avx2.UnpackHigh(third, fourth);
            Vector256<long> lowA = Avx2.UnpackLow(a.AsInt32(), b.AsInt32()).AsInt64();
            Vector256<long> highA = Avx2.UnpackHigh(a.AsInt32(), b.AsInt32()).AsInt64();
            Vector256<long> lowB = Avx2.UnpackLow(c.AsInt32(), d.AsInt32()).AsInt64();
            Vector256<long> highB = Avx2.UnpackHigh(c.AsInt32(), d.AsInt32()).AsInt64();
            first = Avx2.UnpackLow(lowA, lowB).AsInt16();
            second = Avx2.UnpackHigh(lowA, lowB).AsInt16();
            third = Avx2.UnpackLow(highA, highB).AsInt16();
            fourth = Avx2.UnpackHigh(highA, highB).AsInt16();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<short> QuantizeGroupColumn(Vector256<short> values, Vector256<ushort> scale,
            Vector256<ushort> roundingHigh, Vector256<short> carryLimit, Vector128<ushort> shift)
        {
            Vector256<short> sign = Vector256.ShiftRightArithmetic(values, 15);
            Vector256<ushort> magnitude = ((values ^ sign) - sign).AsUInt16();
            Vector256<ushort> low = Avx2.MultiplyLow(magnitude, scale);
            Vector256<ushort> high = Avx2.MultiplyHigh(magnitude, scale);
            Vector256<short> signedLow = low.AsInt16() ^ Vector256.Create(short.MinValue);
            Vector256<ushort> carry = Avx2.CompareGreaterThan(signedLow, carryLimit).AsUInt16();
            Vector256<short> result = Avx2.ShiftRightLogical(high + roundingHigh - carry, shift).AsInt16();
            return (result ^ sign) - sign;
        }

        private static void WriteGroupPair(Vector128<short> first, Vector128<short> second,
            Vector128<short> third, Vector128<short> fourth, Span<int> levels)
        {
            WritePairScan(Vector128.WidenLower(first), Vector128.WidenLower(second),
                Vector128.WidenLower(third), Vector128.WidenLower(fourth), levels[..16]);
            WritePairScan(Vector128.WidenUpper(first), Vector128.WidenUpper(second),
                Vector128.WidenUpper(third), Vector128.WidenUpper(fourth), levels[16..]);
        }
    }
}
