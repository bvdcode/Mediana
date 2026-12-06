// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264InverseTransform
    {
        // Two butterflies amplify a coefficient by at most (7/2)^2 before rounding.
        private const int MaximumNarrowTransformInput = (short.MaxValue - 32) * 4 / 49;
        private static readonly ushort[] NarrowPairLimits = CreateNarrowPairLimits();

        internal static bool TryReconstructNarrowFramePair(ReadOnlySpan<int> levels, int qp, ReadOnlySpan<byte> prediction,
            int predictionStride, Span<byte> pixels, int stride)
        {
            Debug.Assert(levels.Length == 32);
            ref int input = ref MemoryMarshal.GetReference(levels);
            Vector128<short> leftLow = LoadNarrow(ref input, 0);
            Vector128<short> leftHigh = LoadNarrow(ref input, 8);
            Vector128<short> rightLow = LoadNarrow(ref input, 16);
            Vector128<short> rightHigh = LoadNarrow(ref input, 24);
            Vector128<ushort> largest = Sse41.Max(Sse41.Max(Ssse3.Abs(leftLow), Ssse3.Abs(leftHigh)),
                Sse41.Max(Ssse3.Abs(rightLow), Ssse3.Abs(rightHigh)));
            if (largest != Sse41.Min(largest, Vector128.Create(NarrowPairLimits[qp])))
            {
                return false;
            }

            DeinterleaveScan(Sse2.UnpackLow(leftLow, rightLow).AsInt32(), Sse2.UnpackHigh(leftLow, rightLow).AsInt32(),
                Sse2.UnpackLow(leftHigh, rightHigh).AsInt32(), Sse2.UnpackHigh(leftHigh, rightHigh).AsInt32(),
                out Vector128<int> a, out Vector128<int> b, out Vector128<int> c, out Vector128<int> d);
            int index = qp % 6;
            int shift = qp / 6;
            int even = ScaleEven[index] << shift;
            int mixed = ScaleMixed[index] << shift;
            int odd = ScaleOdd[index] << shift;
            Vector128<short> evenScale = Vector128.Create(even | (even << 16), mixed | (mixed << 16),
                even | (even << 16), mixed | (mixed << 16)).AsInt16();
            Vector128<short> oddScale = Vector128.Create(mixed | (mixed << 16), odd | (odd << 16),
                mixed | (mixed << 16), odd | (odd << 16)).AsInt16();
            a = (a.AsInt16() * evenScale).AsInt32();
            b = (b.AsInt16() * oddScale).AsInt32();
            c = (c.AsInt16() * evenScale).AsInt32();
            d = (d.AsInt16() * oddScale).AsInt32();
            InverseNarrowButterfly(ref a, ref b, ref c, ref d);
            H264TransformMatrix.Transpose(ref a, ref b, ref c, ref d);
            InverseNarrowButterfly(ref a, ref b, ref c, ref d);
            WriteNarrowPairRow(a.AsInt16(), prediction, pixels);
            WriteNarrowPairRow(b.AsInt16(), prediction[predictionStride..], pixels[stride..]);
            WriteNarrowPairRow(c.AsInt16(), prediction[(2 * predictionStride)..], pixels[(2 * stride)..]);
            WriteNarrowPairRow(d.AsInt16(), prediction[(3 * predictionStride)..], pixels[(3 * stride)..]);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> LoadNarrow(ref int input, nuint index) =>
            Sse2.PackSignedSaturate(Vector128.LoadUnsafe(ref input, index), Vector128.LoadUnsafe(ref input, index + 4));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void InverseNarrowButterfly(ref Vector128<int> a, ref Vector128<int> b, ref Vector128<int> c, ref Vector128<int> d)
        {
            Vector128<short> sum = a.AsInt16() + c.AsInt16();
            Vector128<short> difference = a.AsInt16() - c.AsInt16();
            Vector128<short> oddSum = b.AsInt16() + (d.AsInt16() >> 1);
            Vector128<short> oddDifference = (b.AsInt16() >> 1) - d.AsInt16();
            a = (sum + oddSum).AsInt32();
            b = (difference + oddDifference).AsInt32();
            c = (difference - oddDifference).AsInt32();
            d = (sum - oddSum).AsInt32();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteNarrowPairRow(Vector128<short> values, ReadOnlySpan<byte> prediction, Span<byte> destination)
        {
            Vector128<byte> scan = Vector128.Create(0x0d0c090805040100UL, 0x0f0e0b0a07060302UL).AsByte();
            Vector128<byte> ordered = Ssse3.Shuffle(((values + Vector128.Create((short)32)) >> 6).AsByte(), scan);
            // The first four samples of each block occupy the low and high halves after the shuffle.
            Vector128<byte> samples = Vector128.CreateScalar(MemoryMarshal.Read<ulong>(prediction)).AsByte();
            Vector128<short> reconstructed = ordered.AsInt16() + Vector128.WidenLower(samples).AsInt16();
            ulong row = Sse2.PackUnsignedSaturate(reconstructed, Vector128<short>.Zero).AsUInt64().GetElement(0);
            MemoryMarshal.Write(destination, in row);
        }

        private static ushort[] CreateNarrowPairLimits()
        {
            ushort[] limits = new ushort[52];
            for (int qp = 0; qp < limits.Length; qp++)
            {
                limits[qp] = (ushort)(MaximumNarrowTransformInput / (ScaleOdd[qp % 6] << (qp / 6)));
            }
            return limits;
        }
    }
}
