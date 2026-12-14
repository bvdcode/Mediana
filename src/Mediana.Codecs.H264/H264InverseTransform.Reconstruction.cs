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
        // Two inverse butterflies amplify a coefficient by at most (7/2)^2 before rounding.
        private const int MaximumVectorInput = 1 << 27;
        private const int MaximumVectorLevel = 16384;
        private static readonly (Vector128<int> Even, Vector128<int> Odd)[] BlockScales = CreateBlockScales();

        internal static bool TryReconstruct4x4(ReadOnlySpan<int> scanned, int qp, int? scaledDc,
            ReadOnlySpan<byte> prediction, int predictionStride, Span<byte> pixels, int stride, bool hasAc = false,
            int maximum = byte.MaxValue, bool field = false)
        {
            if (maximum != byte.MaxValue)
            {
                return TryReconstructWide(scanned, qp, scaledDc, prediction, predictionStride, pixels, stride, maximum, field);
            }
            if (!TryReconstructVector(scanned, qp, scaledDc, prediction, predictionStride, hasAc, field, out Vector128<byte> result))
            {
                return false;
            }
            StoreRows(result, pixels, stride);
            return true;
        }

        internal static bool TryReconstructAndMeasure(ReadOnlySpan<int> scanned, int qp, int? scaledDc,
            ReadOnlySpan<byte> prediction, ReadOnlySpan<byte> source, Span<byte> pixels, int stride, out int error)
        {
            Vector128<byte> result;
            if (scanned.IsEmpty && scaledDc is null)
            {
                result = LoadRows(prediction, stride);
            }
            else if (!TryReconstructVector(scanned, qp, scaledDc, prediction, stride, false, false, out result))
            {
                error = 0;
                return false;
            }
            StoreRows(result, pixels, stride);
            error = H264SampleDifference.SumSquared16(LoadRows(source, stride), result);
            return true;
        }

        private static bool TryReconstructVector(ReadOnlySpan<int> scanned, int qp, int? scaledDc,
            ReadOnlySpan<byte> prediction, int predictionStride, bool hasAc, bool field, out Vector128<byte> result)
        {
            ReadOnlySpan<int> ac = scaledDc.HasValue ? scanned : scanned[1..];
            ref readonly (Vector128<int> Even, Vector128<int> Odd) scale = ref BlockScales[qp];
            if (!hasAc && !ac.ContainsAnyExcept(0))
            {
                long dc = scaledDc ?? (long)scanned[0] * scale.Even.GetElement(0);
                int delta = checked((int)((dc + 32) >> 6));
                Vector128<byte> predicted = LoadRows(prediction, predictionStride);
                result = delta >= 0 ? Vector128.AddSaturate(predicted, Vector128.Create((byte)Math.Min(255, delta)))
                    : Vector128.SubtractSaturate(predicted, Vector128.Create((byte)-Math.Max(-255, delta)));
            }
            else
            {
                if (!TryTransform4x4(scanned, scaledDc, in scale, MaximumVectorLevel, field,
                    out Vector128<short> top, out Vector128<short> bottom))
                {
                    result = default;
                    return false;
                }
                Vector128<byte> predicted = LoadRows(prediction, predictionStride);
                top = Vector128.AddSaturate(top, Vector128.WidenLower(predicted).AsInt16());
                bottom = Vector128.AddSaturate(bottom, Vector128.WidenUpper(predicted).AsInt16());
                result = Sse2.IsSupported
                    ? Sse2.PackUnsignedSaturate(top, bottom)
                    : Vector128.NarrowWithSaturation(Vector128.Max(top, Vector128<short>.Zero).AsUInt16(),
                        Vector128.Max(bottom, Vector128<short>.Zero).AsUInt16());
            }
            return true;
        }

        private static bool TryReconstructWide(ReadOnlySpan<int> scanned, int qp, int? scaledDc,
            ReadOnlySpan<byte> prediction, int predictionStride, Span<byte> pixels, int stride, int maximum, bool field)
        {
            // Each QP step of six beyond the 8-bit range doubles the dequantization scale.
            int levelLimit = MaximumVectorLevel >> Math.Max(0, qp / 6 - 8);
            if (!TryTransform4x4(scanned, scaledDc, in BlockScales[qp], levelLimit, field,
                out Vector128<short> top, out Vector128<short> bottom))
            {
                return false;
            }
            int inputRowBytes = predictionStride * sizeof(ushort);
            int outputRowBytes = stride * sizeof(ushort);
            WriteWidePair(top, prediction, inputRowBytes, pixels, outputRowBytes, maximum);
            WriteWidePair(bottom, prediction[(2 * inputRowBytes)..], inputRowBytes,
                pixels[(2 * outputRowBytes)..], outputRowBytes, maximum);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteWidePair(Vector128<short> residual, ReadOnlySpan<byte> prediction,
            int inputRowBytes, Span<byte> pixels, int outputRowBytes, int maximum)
        {
            Vector128<short> values = Vector128.Create(MemoryMarshal.Read<Vector64<short>>(prediction),
                MemoryMarshal.Read<Vector64<short>>(prediction[inputRowBytes..]));
            Vector128<short> output = H264HighPrecisionReconstruction.AddClipped(values, residual, maximum);
            output.GetLower().AsByte().CopyTo(pixels);
            output.GetUpper().AsByte().CopyTo(pixels[outputRowBytes..]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryTransform4x4(ReadOnlySpan<int> scanned, int? scaledDc,
            in (Vector128<int> Even, Vector128<int> Odd) scale, int levelLimit, bool field,
            out Vector128<short> top, out Vector128<short> bottom)
        {
            if (!TryReadBlock(scanned, scaledDc, levelLimit, field,
                out Vector128<int> a, out Vector128<int> b, out Vector128<int> c, out Vector128<int> d))
            {
                top = bottom = default;
                return false;
            }
            a *= scale.Even;
            b *= scale.Odd;
            c *= scale.Even;
            d *= scale.Odd;
            Inverse4x4(ref a, ref b, ref c, ref d, scaledDc);
            Vector128<int> rounding = Vector128.Create(32);
            top = Vector128.NarrowWithSaturation((a + rounding) >> 6, (b + rounding) >> 6);
            bottom = Vector128.NarrowWithSaturation((c + rounding) >> 6, (d + rounding) >> 6);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryReadBlock(ReadOnlySpan<int> scanned, int? scaledDc, int levelLimit, bool field,
            out Vector128<int> a, out Vector128<int> b, out Vector128<int> c, out Vector128<int> d)
        {
            if (scaledDc is < -MaximumVectorInput or > MaximumVectorInput)
            {
                a = b = c = d = default;
                return false;
            }
            if (!field && Sse41.IsSupported && scanned.Length == (scaledDc.HasValue ? 15 : 16))
            {
                return TryDeinterleaveBoundedScan(scanned, scaledDc.HasValue, levelLimit, out a, out b, out c, out d);
            }
            if (scanned.ContainsAnyExceptInRange(-levelLimit, levelLimit))
            {
                a = b = c = d = default;
                return false;
            }
            ReadOnlySpan<int> ac = scaledDc.HasValue ? scanned : scanned[1..];
            int dc = scaledDc.HasValue ? 0 : scanned[0];
            if (field)
            {
                a = Vector128.Create(dc, ac[0], ac[2], ac[3]);
                b = Vector128.Create(ac[1], ac[4], ac[5], ac[6]);
                c = Vector128.Create(ac[7..]);
                d = Vector128.Create(ac[11..]);
            }
            else
            {
                a = Vector128.Create(dc, ac[1], ac[2], ac[8]);
                b = Vector128.Create(ac[0], ac[3], ac[7], ac[9]);
                c = Vector128.Create(ac[4], ac[6], ac[10], ac[13]);
                d = Vector128.Create(ac[5], ac[11], ac[12], ac[14]);
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Inverse4x4(ref Vector128<int> a, ref Vector128<int> b, ref Vector128<int> c,
            ref Vector128<int> d, int? scaledDc)
        {
            if (scaledDc.HasValue)
            {
                a = a.WithElement(0, scaledDc.Value);
            }
            InverseButterfly(ref a, ref b, ref c, ref d);
            H264TransformMatrix.Transpose(ref a, ref b, ref c, ref d);
            InverseButterfly(ref a, ref b, ref c, ref d);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryDeinterleaveBoundedScan(ReadOnlySpan<int> scanned, bool separateDc, int levelLimit,
            out Vector128<int> a, out Vector128<int> b, out Vector128<int> c, out Vector128<int> d)
        {
            ref int input = ref MemoryMarshal.GetReference(scanned);
            Vector128<int> scan0 = Vector128.LoadUnsafe(ref input);
            nuint start = separateDc ? 3u : 4u;
            if (separateDc)
            {
                scan0 = Sse2.ShiftLeftLogical128BitLane(scan0.AsByte(), 4).AsInt32();
            }
            Vector128<int> scan1 = Vector128.LoadUnsafe(ref input, start);
            Vector128<int> scan2 = Vector128.LoadUnsafe(ref input, start + 4);
            Vector128<int> scan3 = Vector128.LoadUnsafe(ref input, start + 8);
            Vector128<uint> largest = Sse41.Max(Sse41.Max(Ssse3.Abs(scan0), Ssse3.Abs(scan1)),
                Sse41.Max(Ssse3.Abs(scan2), Ssse3.Abs(scan3)));
            if (largest != Sse41.Min(largest, Vector128.Create((uint)levelLimit)))
            {
                a = b = c = d = default;
                return false;
            }
            DeinterleaveScan(scan0, scan1, scan2, scan3, out a, out b, out c, out d);
            return true;
        }

        private static (Vector128<int> Even, Vector128<int> Odd)[] CreateBlockScales()
        {
            int count = new H264Quantizer(14).Maximum + 1;
            (Vector128<int> Even, Vector128<int> Odd)[] factors = new (Vector128<int>, Vector128<int>)[count];
            for (int qp = 0; qp < factors.Length; qp++)
            {
                int index = qp % 6;
                int shift = qp / 6;
                int even = ScaleEven[index] << shift;
                int mixed = ScaleMixed[index] << shift;
                int odd = ScaleOdd[index] << shift;
                factors[qp] = (Vector128.Create(even, mixed, even, mixed), Vector128.Create(mixed, odd, mixed, odd));
            }
            return factors;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void DeinterleaveScan(Vector128<int> scan0, Vector128<int> scan1, Vector128<int> scan2, Vector128<int> scan3,
            out Vector128<int> a, out Vector128<int> b, out Vector128<int> c, out Vector128<int> d)
        {
            a = Sse41.Blend(Sse2.Shuffle(scan0, 0x38).AsInt16(), Sse2.Shuffle(scan2, 0x40).AsInt16(), 0xc0).AsInt32();
            b = Sse41.Blend(Sse2.Shuffle(scan0, 0x01).AsInt16(), Sse2.Shuffle(scan1, 0x00).AsInt16(), 0x0c).AsInt32();
            b = Sse41.Blend(b.AsInt16(), Sse2.Shuffle(scan2, 0x80).AsInt16(), 0xf0).AsInt32();
            c = Sse41.Blend(Sse2.Shuffle(scan1, 0x0d).AsInt16(), Sse2.Shuffle(scan2, 0x30).AsInt16(), 0x30).AsInt32();
            c = Sse41.Blend(c.AsInt16(), Sse2.Shuffle(scan3, 0x80).AsInt16(), 0xc0).AsInt32();
            d = Sse41.Blend(Sse2.Shuffle(scan1, 0x02).AsInt16(), Sse2.Shuffle(scan3, 0xd0).AsInt16(), 0xfc).AsInt32();
        }

        private static void StoreRows(Vector128<byte> result, Span<byte> pixels, int stride)
        {
            Vector128<uint> rows = result.AsUInt32();
            for (int row = 0; row < 4; row++)
            {
                uint samples = rows.GetElement(row);
                MemoryMarshal.Write(pixels[(row * stride)..], in samples);
            }
        }

        private static Vector128<byte> LoadRows(ReadOnlySpan<byte> source, int stride) =>
            Vector128.Create(MemoryMarshal.Read<uint>(source), MemoryMarshal.Read<uint>(source[stride..]),
                MemoryMarshal.Read<uint>(source[(2 * stride)..]), MemoryMarshal.Read<uint>(source[(3 * stride)..])).AsByte();

        private static void InverseButterfly(ref Vector128<int> first, ref Vector128<int> second,
            ref Vector128<int> third, ref Vector128<int> fourth)
        {
            Vector128<int> sum = first + third;
            Vector128<int> difference = first - third;
            Vector128<int> oddDifference = (second >> 1) - fourth;
            Vector128<int> oddSum = second + (fourth >> 1);
            first = sum + oddSum;
            second = difference + oddDifference;
            third = difference - oddDifference;
            fourth = sum - oddSum;
        }
    }
}
