// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Jpeg
{
    internal static class JpegYcbcrWriter
    {
        private const int RedFromCr = 91881;
        private const int GreenFromCb = 22554;
        private const int GreenFromCr = 46802;
        private const int BlueFromCb = 116130;
        private const int ColorRound = 32768;
        private const int ChromaRound = 8;
        private const int ChromaLanes = 8;

        internal static bool TryWriteCentered(in JpegSampleLayout image, Span<byte> pixels, int stride, CancellationToken token)
        {
            if (image.Components.Count != 3)
            {
                return false;
            }
            JpegComponent luma = image.Components[0];
            JpegComponent cb = image.Components[1];
            JpegComponent cr = image.Components[2];
            if (luma.Horizontal != image.MaximumHorizontal || luma.Vertical != image.MaximumVertical ||
                cr.Horizontal != cb.Horizontal || cr.Vertical != cb.Vertical)
            {
                return false;
            }

            bool full = cb.Horizontal == luma.Horizontal && cb.Vertical == luma.Vertical;
            bool verticallySubsampled = cb.Vertical != luma.Vertical;
            if (!full && (cb.Horizontal * 2 != luma.Horizontal || (verticallySubsampled && cb.Vertical * 2 != luma.Vertical)))
            {
                return false;
            }
            int rowBytes = image.Width * 4;
            for (int y = 0; y < image.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> samples = luma.Samples.Span.Slice(y * luma.SampleStride, image.Width);
                if (full)
                {
                    WriteFullRow(samples, cb.Samples.Span.Slice(y * cb.SampleStride, image.Width),
                        cr.Samples.Span.Slice(y * cr.SampleStride, image.Width), pixels.Slice(y * stride, rowBytes));
                    continue;
                }
                JpegChromaRow cbRow = new(cb, y, verticallySubsampled);
                JpegChromaRow crRow = new(cr, y, verticallySubsampled);
                WriteRow(samples, cbRow, crRow, pixels.Slice(y * stride, rowBytes));
            }
            token.ThrowIfCancellationRequested();
            return true;
        }

        private static void WriteFullRow(ReadOnlySpan<byte> luma, ReadOnlySpan<byte> cb,
            ReadOnlySpan<byte> cr, Span<byte> pixels)
        {
            int x = 0;
            if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian)
            {
                for (; x <= luma.Length - 16; x += 16)
                {
                    Vector128<byte> y = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(luma), (nuint)x);
                    Vector128<byte> blue = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(cb), (nuint)x);
                    Vector128<byte> red = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(cr), (nuint)x);
                    Span<byte> destination = pixels.Slice(x * 4, 64);
                    if (Avx2.IsSupported)
                    {
                        WriteSixteen(y, Avx2.ConvertToVector256Int16(blue).AsUInt16(),
                            Avx2.ConvertToVector256Int16(red).AsUInt16(), destination);
                    }
                    else
                    {
                        WriteEight(Vector128.WidenLower(y), Vector128.WidenLower(blue), Vector128.WidenLower(red), destination[..32]);
                        WriteEight(Vector128.WidenUpper(y), Vector128.WidenUpper(blue), Vector128.WidenUpper(red), destination[32..]);
                    }
                }
            }
            for (; x < luma.Length; x++)
            {
                Span<byte> pixel = pixels.Slice(x * 4, 4);
                WriteRgb(pixel, luma[x], cb[x], cr[x]);
                pixel[3] = 255;
            }
        }

        private static void WriteRow(ReadOnlySpan<byte> luma, JpegChromaRow cb, JpegChromaRow cr, Span<byte> pixels)
        {
            int chromaWidth = (luma.Length + 1) / 2;
            WritePair(luma, cb, cr, pixels, 0, chromaWidth);
            int column = 1;
            if (Avx2.IsSupported)
            {
                for (; column + 15 <= chromaWidth; column += ChromaLanes)
                {
                    Vector128<byte> y = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(luma), (nuint)(2 * column));
                    WriteSixteen(y, cb.InterpolateSixteen(column - 1), cr.InterpolateSixteen(column - 1),
                        pixels.Slice(8 * column, 8 * ChromaLanes));
                }
            }
            if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian)
            {
                for (; column + ChromaLanes < chromaWidth; column += ChromaLanes)
                {
                    WriteVectors(luma.Slice(2 * column, 2 * ChromaLanes), cb, cr,
                        pixels.Slice(8 * column, 8 * ChromaLanes), column);
                }
            }
            if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && column > 1 && column < chromaWidth - 1)
            {
                int last = chromaWidth - 1 - ChromaLanes;
                WriteVectors(luma.Slice(2 * last, 2 * ChromaLanes), cb, cr, pixels.Slice(8 * last, 8 * ChromaLanes), last);
                column = chromaWidth - 1;
            }
            for (; column < chromaWidth; column++)
            {
                WritePair(luma, cb, cr, pixels, column, chromaWidth);
            }
        }

        private static void WritePair(ReadOnlySpan<byte> luma, JpegChromaRow cb, JpegChromaRow cr,
            Span<byte> pixels, int column, int chromaWidth)
        {
            int previous = Math.Max(0, column - 1);
            int centerCb = 3 * cb.WeightedSample(column);
            int centerCr = 3 * cr.WeightedSample(column);
            int x = 2 * column;
            Span<byte> left = pixels.Slice(4 * x, 4);
            WriteRgb(left, luma[x],
                (centerCb + cb.WeightedSample(previous) + ChromaRound) >> 4,
                (centerCr + cr.WeightedSample(previous) + ChromaRound) >> 4);
            left[3] = 255;
            if (x + 1 < luma.Length)
            {
                int next = Math.Min(chromaWidth - 1, column + 1);
                Span<byte> right = pixels.Slice(4 * (x + 1), 4);
                WriteRgb(right, luma[x + 1],
                    (centerCb + cb.WeightedSample(next) + ChromaRound) >> 4,
                    (centerCr + cr.WeightedSample(next) + ChromaRound) >> 4);
                right[3] = 255;
            }
        }

        private static void WriteVectors(ReadOnlySpan<byte> luma, JpegChromaRow cb, JpegChromaRow cr,
            Span<byte> pixels, int column)
        {
            Vector128<byte> y = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(luma));
            Upsample(cb, column, out Vector128<ushort> cbFirst, out Vector128<ushort> cbSecond);
            Upsample(cr, column, out Vector128<ushort> crFirst, out Vector128<ushort> crSecond);
            if (Avx2.IsSupported)
            {
                WriteSixteen(y, Vector256.Create(cbFirst, cbSecond), Vector256.Create(crFirst, crSecond), pixels);
                return;
            }
            WriteEight(Vector128.WidenLower(y), cbFirst, crFirst, pixels[..32]);
            WriteEight(Vector128.WidenUpper(y), cbSecond, crSecond, pixels[32..]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Upsample(JpegChromaRow row, int column, out Vector128<ushort> first, out Vector128<ushort> second)
        {
            Vector128<ushort> center = 3 * row.WeightedSamples(column) + Vector128.Create((ushort)ChromaRound);
            Vector128<ushort> even = (center + row.WeightedSamples(column - 1)) >> 4;
            Vector128<ushort> odd = (center + row.WeightedSamples(column + 1)) >> 4;
            first = (Vector128.WidenLower(even) | (Vector128.WidenLower(odd) << 16)).AsUInt16();
            second = (Vector128.WidenUpper(even) | (Vector128.WidenUpper(odd) << 16)).AsUInt16();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteSixteen(Vector128<byte> luma, Vector256<ushort> cbSamples, Vector256<ushort> crSamples,
            Span<byte> pixels)
        {
            // Split off integer chroma terms to fit signed Q15. For 8-bit samples the
            // rounded products match the Q16 equations for every input pair.
            const int unity = 1 << 16;
            Vector256<short> y = Avx2.ConvertToVector256Int16(luma);
            Vector256<short> cb = cbSamples.AsInt16() - Vector256.Create((short)128);
            Vector256<short> cr = crSamples.AsInt16() - Vector256.Create((short)128);
            Vector256<short> red = y + cr + Avx2.MultiplyHighRoundScale(cr, Vector256.Create((short)((RedFromCr - unity) / 2)));
            Vector256<short> blue = y + (cb << 1) + Avx2.MultiplyHighRoundScale(cb, Vector256.Create((short)((BlueFromCb - 2 * unity) / 2)));
            Vector256<short> green = y - cr - Avx2.PackSignedSaturate(
                GreenAdjustment(Avx2.UnpackLow(cb, cr)), GreenAdjustment(Avx2.UnpackHigh(cb, cr)));

            Vector256<byte> rb = Avx2.PackUnsignedSaturate(red, blue);
            Vector256<byte> ga = Avx2.PackUnsignedSaturate(green, Vector256.Create((short)255));
            Vector256<ushort> rg = Avx2.UnpackLow(rb, ga).AsUInt16();
            Vector256<ushort> ba = Avx2.UnpackHigh(rb, ga).AsUInt16();
            Vector256<byte> low = Avx2.UnpackLow(rg, ba).AsByte();
            Vector256<byte> high = Avx2.UnpackHigh(rg, ba).AsByte();
            ref byte start = ref MemoryMarshal.GetReference(pixels);
            Avx2.Permute2x128(low, high, 0x20).StoreUnsafe(ref start);
            Avx2.Permute2x128(low, high, 0x31).StoreUnsafe(ref start, 32);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> GreenAdjustment(Vector256<short> pairs)
        {
            Vector256<short> weights = Vector256.Create(GreenFromCb | (GreenFromCr << 16)).AsInt16();
            return (Avx2.MultiplyAddAdjacent(pairs, weights) + Vector256.Create(ColorRound)) >> 16;
        }

        private static void WriteEight(Vector128<ushort> y, Vector128<ushort> cb, Vector128<ushort> cr, Span<byte> pixels)
        {
            ref byte start = ref MemoryMarshal.GetReference(pixels);
            if (Sse2.IsSupported)
            {
                WriteEightSse2(y.AsInt16(), cb.AsInt16(), cr.AsInt16(), ref start);
                return;
            }
            ConvertFour(Vector128.WidenLower(y).AsInt32(), Vector128.WidenLower(cb).AsInt32(), Vector128.WidenLower(cr).AsInt32())
                .StoreUnsafe(ref start);
            ConvertFour(Vector128.WidenUpper(y).AsInt32(), Vector128.WidenUpper(cb).AsInt32(), Vector128.WidenUpper(cr).AsInt32())
                .StoreUnsafe(ref start, 16);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteEightSse2(Vector128<short> y, Vector128<short> cb, Vector128<short> cr, ref byte start)
        {
            const int unity = 1 << 16;
            cb -= Vector128.Create((short)128);
            cr -= Vector128.Create((short)128);
            // Doubling the input retains the rounding bit in the high half of the Q16 product.
            Vector128<short> r = Sse2.MultiplyHigh(cr << 1, Vector128.Create((short)(RedFromCr - unity)));
            Vector128<short> b = Sse2.MultiplyHigh(cb << 1, Vector128.Create((short)(BlueFromCb - 2 * unity)));
            Vector128<short> red = y + cr + ((r + Vector128<short>.One) >> 1);
            Vector128<short> blue = y + (cb << 1) + ((b + Vector128<short>.One) >> 1);
            Vector128<short> weights = Vector128.Create(GreenFromCb | (GreenFromCr << 16)).AsInt16();
            Vector128<int> low = Sse2.MultiplyAddAdjacent(Sse2.UnpackLow(cb, cr), weights);
            Vector128<int> high = Sse2.MultiplyAddAdjacent(Sse2.UnpackHigh(cb, cr), weights);
            Vector128<int> round = Vector128.Create(ColorRound);
            Vector128<short> green = y - cr - Sse2.PackSignedSaturate((low + round) >> 16, (high + round) >> 16);
            Vector128<byte> rb = Sse2.PackUnsignedSaturate(red, blue);
            Vector128<byte> ga = Sse2.PackUnsignedSaturate(green, Vector128.Create((short)255));
            Vector128<ushort> rg = Sse2.UnpackLow(rb, ga).AsUInt16();
            Vector128<ushort> ba = Sse2.UnpackHigh(rb, ga).AsUInt16();
            Sse2.UnpackLow(rg, ba).AsByte().StoreUnsafe(ref start);
            Sse2.UnpackHigh(rg, ba).AsByte().StoreUnsafe(ref start, 16);
        }

        private static Vector128<byte> ConvertFour(Vector128<int> y, Vector128<int> cb, Vector128<int> cr)
        {
            Vector128<int> round = Vector128.Create(ColorRound);
            cb -= Vector128.Create(128);
            cr -= Vector128.Create(128);
            Vector128<int> red = y + ((RedFromCr * cr + round) >> 16);
            Vector128<int> green = y - ((GreenFromCb * cb + GreenFromCr * cr + round) >> 16);
            Vector128<int> blue = y + ((BlueFromCb * cb + round) >> 16);
            Vector128<int> maximum = Vector128.Create(255);
            red = Vector128.Clamp(red, Vector128<int>.Zero, maximum);
            green = Vector128.Clamp(green, Vector128<int>.Zero, maximum);
            blue = Vector128.Clamp(blue, Vector128<int>.Zero, maximum);
            return (red.AsUInt32() | (green.AsUInt32() << 8) | (blue.AsUInt32() << 16) | Vector128.Create(0xff000000u)).AsByte();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void WriteRgb(Span<byte> pixel, int y, int cb, int cr)
        {
            cb -= 128;
            cr -= 128;
            pixel[0] = (byte)Math.Clamp(y + ((RedFromCr * cr + ColorRound) >> 16), 0, 255);
            pixel[1] = (byte)Math.Clamp(y - ((GreenFromCb * cb + GreenFromCr * cr + ColorRound) >> 16), 0, 255);
            pixel[2] = (byte)Math.Clamp(y + ((BlueFromCb * cb + ColorRound) >> 16), 0, 255);
        }
    }
}
