// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;
using Mediana.Codecs.Transforms;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    internal static class HuffYuvYuvPicture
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

            int fieldStride = configuration.FieldStride;
            HuffYuvPredictor predictor = configuration.Predictor;
            for (int row = 1; row < configuration.Height; row++)
            {
                token.ThrowIfCancellationRequested();
                y = Row(pixels, luma, row);
                int chromaRow = GetChromaRow(configuration, row);
                if (chromaRow < 0)
                {
                    for (int x = 0; x < y.Length; x++)
                    {
                        y[x] = tables.First.Decode(ref bits);
                    }
                    AddPrediction(pixels, y, luma, row - fieldStride, predictor, 4, ref leftY, ref topY);
                    continue;
                }
                u = Row(pixels, cb, chromaRow);
                v = Row(pixels, cr, chromaRow);
                ReadResiduals(ref bits, tables, y, u, v);
                int aboveChroma = chromaRow - fieldStride;
                int aboveLuma = aboveChroma < 0 ? -1 : row - fieldStride;
                AddPrediction(pixels, y, luma, aboveLuma, predictor, 4, ref leftY, ref topY);
                AddPrediction(pixels, u, cb, aboveChroma, predictor, 2, ref leftU, ref topU);
                AddPrediction(pixels, v, cr, aboveChroma, predictor, 2, ref leftV, ref topV);
            }
        }

        private static int GetChromaRow(HuffYuvConfiguration configuration, int row)
        {
            if (configuration.CodedBits == 16)
            {
                return row;
            }
            if (configuration.Predictor == HuffYuvPredictor.Median)
            {
                if (row <= configuration.FieldStride)
                {
                    return row;
                }
                if (row / 2 <= configuration.FieldStride)
                {
                    return -1;
                }
            }
            return (row & 1) == 0 ? row / 2 : -1;
        }

        private static void AddPrediction(Span<byte> pixels, Span<byte> line, PlaneLayout plane, int above,
            HuffYuvPredictor predictor, int leftPrefix, ref byte left, ref byte diagonal)
        {
            switch (predictor)
            {
                case HuffYuvPredictor.Left:
                case HuffYuvPredictor.Gradient when above < 0:
                case HuffYuvPredictor.Median when above < 0:
                    AddLeft(line, ref left);
                    break;
                case HuffYuvPredictor.Gradient:
                    AddGradient(line, Row(pixels, plane, above), ref left);
                    break;
                case HuffYuvPredictor.Median:
                    AddMedian(line, Row(pixels, plane, above), above == 0 ? leftPrefix : 0, ref left, ref diagonal);
                    break;
                default:
                    throw new InvalidOperationException("The HuffYUV predictor is invalid.");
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
                int prediction = ByteMedianPredictor.Select(previous, top, gradient);
                previous = line[x] = (byte)(line[x] + prediction);
                diagonal = top;
            }
            left = previous;
            aboveLeft = diagonal;
        }
    }
}
