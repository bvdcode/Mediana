// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    internal static class HuffYuvYuv422Picture
    {
        internal static void Decode(ref WordSwappedBitReader bits, uint seed, HuffYuvConfiguration configuration,
            HuffYuvTables tables, Span<byte> pixels, ReadOnlySpan<PlaneLayout> layout, CancellationToken token)
        {
            PlaneLayout luma = layout[0], cb = layout[1], cr = layout[2];
            Span<byte> y = Row(pixels, luma, 0), u = Row(pixels, cb, 0), v = Row(pixels, cr, 0);
            byte leftY = (byte)(seed >> 16), leftU = (byte)(seed >> 8), leftV = (byte)(seed >> 24);
            byte topY = 0, topU = 0, topV = 0;
            y[0] = (byte)seed;
            y[1] = leftY;
            u[0] = leftU;
            v[0] = leftV;
            ReadResiduals(ref bits, tables, y[2..], u[1..], v[1..]);
            AddLeft(y[2..], ref leftY);
            AddLeft(u[1..], ref leftU);
            AddLeft(v[1..], ref leftV);

            for (int row = 1; row < configuration.Height; row++)
            {
                token.ThrowIfCancellationRequested();
                y = Row(pixels, luma, row);
                u = Row(pixels, cb, row);
                v = Row(pixels, cr, row);
                ReadResiduals(ref bits, tables, y, u, v);
                int above = row - configuration.FieldStride;
                switch (configuration.Predictor)
                {
                    case HuffYuvPredictor.Left:
                    case HuffYuvPredictor.Gradient when above < 0:
                    case HuffYuvPredictor.Median when above < 0:
                        AddLeft(y, ref leftY);
                        AddLeft(u, ref leftU);
                        AddLeft(v, ref leftV);
                        break;
                    case HuffYuvPredictor.Gradient:
                        AddGradient(y, Row(pixels, luma, above), ref leftY);
                        AddGradient(u, Row(pixels, cb, above), ref leftU);
                        AddGradient(v, Row(pixels, cr, above), ref leftV);
                        break;
                    case HuffYuvPredictor.Median:
                        int first = above == 0 ? 4 : 0;
                        AddMedian(y, Row(pixels, luma, above), first, ref leftY, ref topY);
                        AddMedian(u, Row(pixels, cb, above), first / 2, ref leftU, ref topU);
                        AddMedian(v, Row(pixels, cr, above), first / 2, ref leftV, ref topV);
                        break;
                    default:
                        throw new InvalidOperationException("The HuffYUV predictor is invalid.");
                }
            }
        }

        private static Span<byte> Row(Span<byte> pixels, PlaneLayout plane, int row) =>
            pixels.Slice(plane.Offset + row * plane.Stride, plane.RowBytes);

        private static void ReadResiduals(ref WordSwappedBitReader bits, HuffYuvTables tables, Span<byte> y, Span<byte> u, Span<byte> v)
        {
            HuffYuvCodebook luma = tables.First, cb = tables.Second, cr = tables.Third;
            for (int pair = 0; pair < u.Length; pair++)
            {
                y[2 * pair] = luma.Decode(ref bits);
                u[pair] = cb.Decode(ref bits);
                y[2 * pair + 1] = luma.Decode(ref bits);
                v[pair] = cr.Decode(ref bits);
            }
        }

        private static void AddLeft(Span<byte> line, ref byte left)
        {
            byte previous = left;
            for (int x = 0; x < line.Length; x++)
            {
                previous = line[x] = (byte)(previous + line[x]);
            }
            left = previous;
        }

        private static void AddGradient(Span<byte> line, ReadOnlySpan<byte> above, ref byte left)
        {
            byte previous = left;
            for (int x = 0; x < line.Length; x++)
            {
                previous = (byte)(previous + line[x]);
                line[x] = (byte)(previous + above[x]);
            }
            left = previous;
        }

        private static void AddMedian(Span<byte> line, ReadOnlySpan<byte> above, int leftPrefix, ref byte left, ref byte aboveLeft)
        {
            if (leftPrefix != 0)
            {
                AddLeft(line[..leftPrefix], ref left);
                aboveLeft = above[leftPrefix - 1];
            }
            byte previous = left;
            byte diagonal = aboveLeft;
            for (int x = leftPrefix; x < line.Length; x++)
            {
                byte top = above[x];
                byte gradient = (byte)(previous + top - diagonal);
                int prediction = Math.Clamp(gradient, Math.Min(previous, top), Math.Max(previous, top));
                previous = line[x] = (byte)(line[x] + prediction);
                diagonal = top;
            }
            left = previous;
            aboveLeft = diagonal;
        }
    }
}
