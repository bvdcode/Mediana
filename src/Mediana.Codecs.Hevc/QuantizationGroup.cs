// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;

namespace Mediana.Codecs.Hevc
{
    internal class QuantizationGroup(HevcSliceHeader slice, HevcCabacReader reader, CodingBlockMap blocks)
    {
        private int previousQp = slice.Qp;
        private int currentQp = slice.Qp;
        private bool deltaCoded;
        private bool chromaOffsetCoded;
        private int chromaOffsetCb, chromaOffsetCr;

        public void ResetPredictor()
        {
            previousQp = slice.Qp;
            currentQp = slice.Qp;
        }

        public void Begin(int x, int y, int log2Size)
        {
            PictureParameters pps = slice.Picture;
            SequenceParameters sps = pps.Sequence;
            if (slice.ChromaQpOffsetEnabled && log2Size >= pps.Log2MinChromaQpOffsetSize)
            {
                chromaOffsetCoded = false;
            }
            if (!pps.CuQpDelta || (log2Size < (sps.Log2Ctb - pps.QpDeltaDepth)))
            {
                return;
            }
            int left = NeighbourQp(x - 1, y, x, y);
            int top = NeighbourQp(x, y - 1, x, y);
            currentQp = (left + top + 1) >> 1;
            deltaCoded = false;
        }

        public void ReadChromaOffset()
        {
            if (!slice.ChromaQpOffsetEnabled || chromaOffsetCoded) { return; }
            chromaOffsetCoded = true;
            chromaOffsetCb = 0;
            chromaOffsetCr = 0;
            if (!reader.Read(CabacElement.ChromaQpOffsetFlag)) { return; }

            (int Cb, int Cr)[] offsets = slice.Picture.ChromaQpOffsets;
            int index = 0;
            while (index + 1 < offsets.Length && reader.Read(CabacElement.ChromaQpOffsetIndex)) { index++; }
            (chromaOffsetCb, chromaOffsetCr) = offsets[index];
        }

        public void ReadDelta()
        {
            if (!slice.Picture.CuQpDelta || deltaCoded)
            {
                return;
            }
            int offset = 6 * (slice.Picture.Sequence.LumaBitDepth - 8);
            int delta = reader.QpDelta(offset);
            currentQp = ((currentQp + delta + 52 + (2 * offset)) % (52 + offset)) - offset;
            deltaCoded = true;
        }

        public int ForComponent(int component)
        {
            if (component == 0)
            {
                return currentQp + 6 * (slice.Picture.Sequence.LumaBitDepth - 8);
            }
            int depthOffset = 6 * (slice.Picture.Sequence.ChromaBitDepth - 8);
            int colourOffset;
            switch (component)
            {
                case 1:
                    colourOffset = slice.CbQpOffset + slice.Picture.CbQpOffset + chromaOffsetCb;
                    break;
                case 2:
                    colourOffset = slice.CrQpOffset + slice.Picture.CrQpOffset + chromaOffsetCr;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(component));
            }

            int qp = Math.Min(57, Math.Max(-depthOffset, currentQp + colourOffset));
            return QuantizationMath.Chroma(qp, slice.Picture.Sequence.ChromaFormat) + depthOffset;
        }

        public void CompleteCodingUnit(int x, int y, int size)
        {
            blocks.SetQp(x, y, size, size, currentQp);
            previousQp = currentQp;
        }

        private int NeighbourQp(int x, int y, int currentX, int currentY)
        {
            int log2Ctb = slice.Picture.Sequence.Log2Ctb;
            if ((x < 0) || (y < 0) || ((x >> log2Ctb) != (currentX >> log2Ctb)) || ((y >> log2Ctb) != (currentY >> log2Ctb)))
            {
                return previousQp;
            }

            int qp = blocks.Depth(x, y) < 0 ? int.MinValue : blocks.Qp(x, y);
            return qp == int.MinValue ? previousQp : qp;
        }
    }
}
