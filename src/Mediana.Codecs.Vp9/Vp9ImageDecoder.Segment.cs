// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Vp9
{
    internal ref partial struct Vp9ImageDecoder<T> where T : unmanaged, IBinaryInteger<T>
    {
        private int Segment(ref Vp9BooleanReader bits, int row, int column, int size)
        {
            if (!header.Segmentation)
            {
                return 0;
            }
            if (header.IsIntra)
            {
                return header.UpdateSegmentMap ? bits.Tree(SegmentTree, header.SegmentTree) : 0;
            }
            if (!header.UpdateSegmentMap)
            {
                return PredictSegment(row, column, size);
            }
            if (!header.TemporalSegments)
            {
                return bits.Tree(SegmentTree, header.SegmentTree);
            }

            bool reuse = bits.Read(header.SegmentPrediction[aboveSegment[column] + leftSegment[row & 7]]);
            byte predictionContext = reuse ? (byte)1 : (byte)0;
            aboveSegment.Slice(column, Math.Max(1, Widths[size] / 8)).Fill(predictionContext);
            for (int y = 0; y < Math.Max(1, Heights[size] / 8); y++)
            {
                leftSegment[(row + y) & 7] = predictionContext;
            }
            return reuse ? PredictSegment(row, column, size) : bits.Tree(SegmentTree, header.SegmentTree);
        }

        private int PredictSegment(int row, int column, int size)
        {
            if (previousSegments.IsEmpty)
            {
                return 0;
            }

            int bottom = Math.Min(header.MiRows, row + Math.Max(1, Heights[size] / 8));
            int right = Math.Min(header.MiColumns, column + Math.Max(1, Widths[size] / 8));
            int predicted = 7;
            for (int y = row; y < bottom; y++)
            {
                ReadOnlySpan<byte> segmentRow = previousSegments.Slice(y * miStride + column, right - column);
                foreach (byte segment in segmentRow)
                {
                    predicted = Math.Min(predicted, segment);
                }
            }
            return predicted;
        }
    }
}
