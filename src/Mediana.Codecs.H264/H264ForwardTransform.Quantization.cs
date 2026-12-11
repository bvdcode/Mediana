// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264ForwardTransform
    {
        private static ReadOnlySpan<int> Scan => H264CoefficientScans.Frame4x4;
        private static ReadOnlySpan<byte> ScanScales => [0, 1, 1, 0, 2, 0, 1, 1, 1, 1, 2, 0, 2, 1, 1, 2];
        private static ReadOnlySpan<int> Even => [13107, 11916, 10082, 9362, 8192, 7282];
        private static ReadOnlySpan<int> Mixed => [8066, 7490, 6554, 5825, 5243, 4559];
        private static ReadOnlySpan<int> Odd => [5243, 4660, 4194, 3647, 3355, 2893];

        private static readonly H264SkipResidualBounds[] SkipBounds = CreateSkipBounds();

        public static H264SkipResidualBounds GetSkipBounds(int qp) => SkipBounds[qp];

        private static H264SkipResidualBounds[] CreateSkipBounds()
        {
            H264SkipResidualBounds[] bounds = new H264SkipResidualBounds[52];
            for (int qp = 0; qp < bounds.Length; qp++)
            {
                bounds[qp] = CalculateSkipBounds(qp);
            }
            return bounds;
        }

        private static H264SkipResidualBounds CalculateSkipBounds(int qp)
        {
            int chromaQp = H264InverseTransform.ChromaQp(qp, 0);
            int chromaStep = 1 << (16 + chromaQp / 6);
            // L1 norms of the 4x4 transform basis are 16, 24 or 36. Chroma DC spans four blocks.
            int chromaDc = (chromaStep - 1 - chromaStep / 3) / (64 * Even[chromaQp % 6]);
            return new(TransformBound(qp), (byte)Math.Min(chromaDc, TransformBound(chromaQp)));
        }

        private static byte TransformBound(int qp)
        {
            int step = 1 << (15 + qp / 6);
            int index = qp % 6;
            int maximum = Math.Max(16 * Even[index], Math.Max(24 * Mixed[index], 36 * Odd[index]));
            return (byte)((step - 1 - step / 3) / maximum);
        }

        public static int QuantizeConstantBlock(int sampleDifference, int qp, bool chroma)
        {
            // A constant 4x4 residual has only DC. Chroma combines four identical DC inputs.
            int shift = (chroma ? 16 : 15) + qp / 6;
            int dc = sampleDifference * (chroma ? 64 : 16);
            return Quantize(dc, Even[qp % 6], shift, (1L << shift) / 3);
        }

        public static void Quantize4x4(ReadOnlySpan<int> transformed, int qp, Span<int> scanned)
        {
            if (transformed.Length != 16 || scanned.Length is not (15 or 16) || qp is < 0 or > 51)
            {
                throw new ArgumentException("The forward H.264 quantizer configuration is invalid.");
            }
            int skip = 16 - scanned.Length;
            int remainder = qp % 6;
            Span<int> scales = stackalloc int[3] { Even[remainder], Mixed[remainder], Odd[remainder] };
            int shift = 15 + qp / 6;
            long rounding = (1L << shift) / 3;
            if (Sse2.IsSupported)
            {
                QuantizeSse2(transformed, scales, shift, rounding, scanned);
                return;
            }
            for (int index = skip; index < 16; index++)
            {
                int position = Scan[index];
                scanned[index - skip] = Quantize(transformed[position], scales[ScanScales[index]], shift, rounding);
            }
        }

        public static void ChromaDc(ReadOnlySpan<int> dc, int qp, Span<int> levels)
        {
            if (dc.Length != 4 || levels.Length != 4 || qp is < 0 or > 51)
            {
                throw new ArgumentException("The forward H.264 chroma DC transform requires four coefficients.");
            }
            int a = dc[0] + dc[1];
            int b = dc[0] - dc[1];
            int c = dc[2] + dc[3];
            int d = dc[2] - dc[3];
            int shift = 16 + qp / 6;
            int scale = Even[qp % 6];
            long rounding = (1L << shift) / 3;
            levels[0] = Quantize(a + c, scale, shift, rounding);
            levels[1] = Quantize(b + d, scale, shift, rounding);
            levels[2] = Quantize(a - c, scale, shift, rounding);
            levels[3] = Quantize(b - d, scale, shift, rounding);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Quantize(int value, int scale, int shift, long rounding)
        {
            long magnitude = ((long)Math.Abs(value) * scale + rounding) >> shift;
            return checked((int)(value < 0 ? -magnitude : magnitude));
        }

        internal static int QuantizeSwitchingLevel(int value, int qp, int position, bool chromaDc)
        {
            int index = qp % 6;
            int parity = (position & 1) + ((position >> 2) & 1);
            int scale = parity switch
            {
                0 => Even[index],
                1 => Mixed[index],
                2 => Odd[index],
                _ => throw new ArgumentOutOfRangeException(nameof(position))
            };
            int shift = (chromaDc ? 16 : 15) + qp / 6;
            return Quantize(value, scale, shift, 1L << (shift - 1));
        }

        private static void QuantizeSse2(ReadOnlySpan<int> transformed, ReadOnlySpan<int> scales,
            int shift, long rounding, Span<int> scanned)
        {
            Vector128<int> first = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(transformed));
            Vector128<int> second = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(transformed), 4);
            Vector128<int> third = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(transformed), 8);
            Vector128<int> fourth = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(transformed), 12);
            int skip = 16 - scanned.Length;
            if (skip != 0)
            {
                first &= Vector128.Create(0, -1, -1, -1);
            }
            Vector128<int> minimum = Vector128.Create(int.MinValue);
            Vector128<int> invalid = Vector128.Equals(first, minimum) | Vector128.Equals(second, minimum) |
                Vector128.Equals(third, minimum) | Vector128.Equals(fourth, minimum);
            if (invalid.ExtractMostSignificantBits() != 0)
            {
                throw new OverflowException("The forward H.264 quantizer cannot represent the minimum integer magnitude.");
            }
            Vector128<uint> even = Vector128.Create((uint)scales[0]);
            Vector128<uint> mixed = Vector128.Create((uint)scales[1]);
            Vector128<uint> odd = Vector128.Create((uint)scales[2]);
            Vector128<ulong> bias = Vector128.Create((ulong)rounding);
            Vector128<ulong> shiftCount = Vector128.CreateScalar((ulong)shift);
            first = QuantizeRow(first, even, mixed, bias, shiftCount);
            second = QuantizeRow(second, mixed, odd, bias, shiftCount);
            third = QuantizeRow(third, even, mixed, bias, shiftCount);
            fourth = QuantizeRow(fourth, mixed, odd, bias, shiftCount);
            WriteQuantizedScan(first, second, third, fourth, scanned);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteQuantizedScan(Vector128<int> first, Vector128<int> second,
            Vector128<int> third, Vector128<int> fourth, Span<int> scanned)
        {
            Vector128<int> firstGroup = Sse2.UnpackLow(first.AsInt64(), Sse2.UnpackLow(second, third).AsInt64()).AsInt32();
            Vector128<int> secondGroup = Sse2.Shuffle(Sse.Shuffle(first.AsSingle(), second.AsSingle(), 0x9E).AsInt32(), 0xD2);
            Vector128<int> thirdGroup = Sse2.Shuffle(Sse.Shuffle(third.AsSingle(), fourth.AsSingle(), 0x49).AsInt32(), 0x78);
            Vector128<int> fourthGroup = Sse2.UnpackHigh(Sse2.UnpackHigh(second, third).AsInt64(), fourth.AsInt64()).AsInt32();
            if (scanned.Length == 16)
            {
                firstGroup.StoreUnsafe(ref MemoryMarshal.GetReference(scanned));
                secondGroup.StoreUnsafe(ref MemoryMarshal.GetReference(scanned), 4);
                thirdGroup.StoreUnsafe(ref MemoryMarshal.GetReference(scanned), 8);
                fourthGroup.StoreUnsafe(ref MemoryMarshal.GetReference(scanned), 12);
            }
            else
            {
                Sse2.ShiftRightLogical128BitLane(firstGroup, 4).GetLower().StoreUnsafe(ref MemoryMarshal.GetReference(scanned));
                scanned[2] = firstGroup.GetElement(3);
                secondGroup.StoreUnsafe(ref MemoryMarshal.GetReference(scanned), 3);
                thirdGroup.StoreUnsafe(ref MemoryMarshal.GetReference(scanned), 7);
                fourthGroup.StoreUnsafe(ref MemoryMarshal.GetReference(scanned), 11);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> QuantizeRow(Vector128<int> values, Vector128<uint> evenScale,
            Vector128<uint> oddScale, Vector128<ulong> bias, Vector128<ulong> shift)
        {
            Vector128<int> sign = Vector128.ShiftRightArithmetic(values, 31);
            Vector128<uint> magnitude = ((values ^ sign) - sign).AsUInt32();
            Vector128<ulong> even = Sse2.ShiftRightLogical(Sse2.Multiply(magnitude, evenScale) + bias, shift);
            Vector128<uint> oddMagnitude = Sse2.ShiftRightLogical128BitLane(magnitude, 4);
            Vector128<ulong> odd = Sse2.ShiftRightLogical(Sse2.Multiply(oddMagnitude, oddScale) + bias, shift);
            Vector128<ulong> low = Sse2.UnpackLow(even.AsUInt32(), odd.AsUInt32()).AsUInt64();
            Vector128<ulong> high = Sse2.UnpackHigh(even.AsUInt32(), odd.AsUInt32()).AsUInt64();
            Vector128<int> levels = Sse2.UnpackLow(low, high).AsInt32();
            return (levels ^ sign) - sign;
        }
    }
}
