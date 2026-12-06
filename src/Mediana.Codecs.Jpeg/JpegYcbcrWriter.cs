// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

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

        internal static bool TryWriteCentered(in JpegSampleLayout image, Span<byte> pixels, CancellationToken token)
        {
            if (image.Components.Count != 3)
            {
                return false;
            }
            JpegComponent luma = image.Components[0];
            JpegComponent cb = image.Components[1];
            JpegComponent cr = image.Components[2];
            if (luma.Horizontal != image.MaximumHorizontal || luma.Vertical != image.MaximumVertical ||
                cb.Horizontal * 2 != luma.Horizontal || cr.Horizontal != cb.Horizontal ||
                cr.Vertical != cb.Vertical || (cb.Vertical != luma.Vertical && cb.Vertical * 2 != luma.Vertical))
            {
                return false;
            }

            bool verticallySubsampled = cb.Vertical != luma.Vertical;
            int outputStride = image.Width * 4;
            for (int y = 0; y < image.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> samples = luma.Samples.Span.Slice(y * luma.SampleStride, image.Width);
                JpegChromaRow cbRow = new(cb, y, verticallySubsampled);
                JpegChromaRow crRow = new(cr, y, verticallySubsampled);
                WriteRow(samples, cbRow, crRow, pixels.Slice(y * outputStride, outputStride));
            }
            token.ThrowIfCancellationRequested();
            return true;
        }

        private static void WriteRow(ReadOnlySpan<byte> luma, JpegChromaRow cb, JpegChromaRow cr, Span<byte> pixels)
        {
            int chromaWidth = (luma.Length + 1) / 2;
            WritePair(luma, cb, cr, pixels, 0, chromaWidth);
            int column = 1;
            if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian)
            {
                for (; column + ChromaLanes < chromaWidth; column += ChromaLanes)
                {
                    WriteVectors(luma.Slice(2 * column, 2 * ChromaLanes), cb, cr,
                        pixels.Slice(8 * column, 8 * ChromaLanes), column);
                }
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
            WriteEight(Vector128.WidenLower(y), cbFirst, crFirst, pixels[..32]);
            WriteEight(Vector128.WidenUpper(y), cbSecond, crSecond, pixels[32..]);
        }

        private static void Upsample(JpegChromaRow row, int column, out Vector128<ushort> first, out Vector128<ushort> second)
        {
            Vector128<ushort> center = 3 * row.WeightedSamples(column) + Vector128.Create((ushort)ChromaRound);
            Vector128<ushort> even = (center + row.WeightedSamples(column - 1)) >> 4;
            Vector128<ushort> odd = (center + row.WeightedSamples(column + 1)) >> 4;
            first = (Vector128.WidenLower(even) | (Vector128.WidenLower(odd) << 16)).AsUInt16();
            second = (Vector128.WidenUpper(even) | (Vector128.WidenUpper(odd) << 16)).AsUInt16();
        }

        private static void WriteEight(Vector128<ushort> y, Vector128<ushort> cb, Vector128<ushort> cr, Span<byte> pixels)
        {
            ref byte start = ref MemoryMarshal.GetReference(pixels);
            ConvertFour(Vector128.WidenLower(y).AsInt32(), Vector128.WidenLower(cb).AsInt32(), Vector128.WidenLower(cr).AsInt32())
                .StoreUnsafe(ref start);
            ConvertFour(Vector128.WidenUpper(y).AsInt32(), Vector128.WidenUpper(cb).AsInt32(), Vector128.WidenUpper(cr).AsInt32())
                .StoreUnsafe(ref start, 16);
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
