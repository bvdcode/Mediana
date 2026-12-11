// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;

namespace Mediana.Codecs.Hevc
{
    internal static class DeblockingFilter
    {
        public static void Apply(DecodedPicture picture, HevcSliceHeader slice, CodingBlockMap blocks, HevcMotionField? motion = null)
        {
            for (int direction = 0; direction < 2; direction++)
            {
                bool vertical = direction == 0;
                if (picture.Luma.BitDepth == 8)
                {
                    LumaEdges<byte, ByteSampleFormat>(picture.Luma.ByteView, slice, blocks, motion, vertical);
                }
                else
                {
                    LumaEdges<ushort, WordSampleFormat>(picture.Luma.WordView, slice, blocks, motion, vertical);
                }
                if (picture.Cb is SamplePlane cb && picture.Cr is SamplePlane cr)
                {
                    ApplyChroma(cb, cr, slice, blocks, vertical);
                }
            }
        }

        private static void ApplyChroma(SamplePlane cb, SamplePlane cr, HevcSliceHeader slice, CodingBlockMap blocks, bool vertical)
        {
            if (cb.BitDepth == 8)
            {
                ChromaEdges<byte, ByteSampleFormat>(cb.ByteView, cr.ByteView, slice, blocks, vertical);
            }
            else
            {
                ChromaEdges<ushort, WordSampleFormat>(cb.WordView, cr.WordView, slice, blocks, vertical);
            }
        }

        private static void LumaEdges<TSample, TFormat>(SamplePlaneView<TSample> plane, HevcSliceHeader slice, CodingBlockMap blocks, HevcMotionField? motion, bool vertical)
            where TSample : unmanaged
            where TFormat : struct, ISampleFormat<TSample>
        {
            int acrossEnd = vertical ? plane.Width : plane.Height;
            int alongEnd = vertical ? plane.Height : plane.Width;
            for (int across = 8; across < acrossEnd; across += 8)
            {
                for (int along = 0; along < alongEnd; along += 4)
                {
                    int x = vertical ? across : along;
                    int y = vertical ? along : across;
                    if (blocks.Boundary(x, y, vertical))
                    {
                        HevcSliceHeader current = blocks.Partitions?.SliceAt(x, y) ?? slice;
                        int px = vertical ? x - 1 : x;
                        int py = vertical ? y : y - 1;
                        if (!current.DeblockingDisabled && (blocks.Partitions is null || blocks.Partitions.CanFilter(x, y, px, py)))
                        {
                            LumaEdge<TSample, TFormat>(plane, current, blocks, motion, x, y, vertical);
                        }
                    }
                }
            }
        }

        private static void LumaEdge<TSample, TFormat>(SamplePlaneView<TSample> plane, HevcSliceHeader slice, CodingBlockMap blocks, HevcMotionField? motion, int x, int y, bool vertical)
            where TSample : unmanaged
            where TFormat : struct, ISampleFormat<TSample>
        {
            int px = vertical ? x - 1 : x;
            int py = vertical ? y : y - 1;
            int strength = HevcBoundaryStrength.Get(blocks, motion, x, y, vertical);
            if (strength == 0) { return; }
            int qp = (blocks.Qp(x, y) + blocks.Qp(px, py) + 1) >> 1;
            int depth = slice.Picture.Sequence.LumaBitDepth;
            int beta = DeblockingThresholds.Beta(qp + slice.BetaOffset, depth);
            int tc = DeblockingThresholds.Tc(qp + 2 * (strength - 1) + slice.TcOffset, depth);
            if ((beta == 0) || (tc == 0))
            {
                return;
            }

            bool writeP = !blocks.LoopFilterDisabled(px, py);
            bool writeQ = !blocks.LoopFilterDisabled(x, y);
            if (!writeP && !writeQ) { return; }

            Span<int> samples = stackalloc int[32];
            ReadLumaEdge<TSample, TFormat>(plane, samples, x, y, vertical);
            if (DeblockingKernel.Luma(samples, beta, tc, depth, writeP, writeQ))
            {
                WriteLumaEdge<TSample, TFormat>(plane, samples, x, y, vertical);
            }
        }

        private static void ReadLumaEdge<TSample, TFormat>(SamplePlaneView<TSample> plane, Span<int> samples, int x, int y, bool vertical)
            where TSample : unmanaged
            where TFormat : struct, ISampleFormat<TSample>
        {
            if (vertical)
            {
                for (int k = 0; k < 4; k++)
                {
                    ReadOnlySpan<TSample> row = plane.Row(y + k).Slice(x - 4, 8);
                    for (int i = 0; i < 8; i++)
                    {
                        samples[(k * 8) + i] = default(TFormat).Read(row[i]);
                    }
                }
            }
            else
            {
                for (int i = 0; i < 8; i++)
                {
                    ReadOnlySpan<TSample> row = plane.Row((y + i) - 4).Slice(x, 4);
                    for (int k = 0; k < 4; k++)
                    {
                        samples[(k * 8) + i] = default(TFormat).Read(row[k]);
                    }
                }
            }
        }

        private static void WriteLumaEdge<TSample, TFormat>(SamplePlaneView<TSample> plane, ReadOnlySpan<int> samples, int x, int y, bool vertical)
            where TSample : unmanaged
            where TFormat : struct, ISampleFormat<TSample>
        {
            if (vertical)
            {
                for (int k = 0; k < 4; k++)
                {
                    Span<TSample> row = plane.Row(y + k).Slice(x - 3, 6);
                    for (int i = 0; i < 6; i++)
                    {
                        row[i] = default(TFormat).Write(samples[(k * 8) + i + 1]);
                    }
                }
            }
            else
            {
                for (int i = 1; i <= 6; i++)
                {
                    Span<TSample> row = plane.Row((y + i) - 4).Slice(x, 4);
                    for (int k = 0; k < 4; k++)
                    {
                        row[k] = default(TFormat).Write(samples[(k * 8) + i]);
                    }
                }
            }
        }

        private static void ChromaEdges<TSample, TFormat>(SamplePlaneView<TSample> cb, SamplePlaneView<TSample> cr,
            HevcSliceHeader slice, CodingBlockMap blocks, bool vertical)
            where TSample : unmanaged
            where TFormat : struct, ISampleFormat<TSample>
        {
            SequenceParameters sequence = slice.Picture.Sequence;
            int acrossEnd = vertical ? cb.Width : cb.Height;
            int alongEnd = vertical ? cb.Height : cb.Width;
            int alongX = vertical ? 0 : 1;
            int alongY = vertical ? 1 : 0;
            int acrossX = alongY;
            int acrossY = alongX;
            int scaleX = sequence.SubWidthC;
            int scaleY = sequence.SubHeightC;
            int depth = sequence.ChromaBitDepth;
            int cbQpOffset = slice.Picture.CbQpOffset;
            int crQpOffset = slice.Picture.CrQpOffset;
            PicturePartitions? partitions = blocks.Partitions;
            Span<int> samples = stackalloc int[4];
            for (int across = 8; across < acrossEnd; across += 8)
            {
                for (int along = 0; along < alongEnd; along += 4)
                {
                    int x = vertical ? across : along;
                    int y = vertical ? along : across;
                    int qx = x * scaleX;
                    int qy = y * scaleY;
                    int px = qx - acrossX;
                    int py = qy - acrossY;
                    if (!blocks.Boundary(qx, qy, vertical) || !HevcBoundaryStrength.HasIntraSide(blocks, qx, qy, px, py))
                    {
                        continue;
                    }
                    HevcSliceHeader current = partitions?.SliceAt(qx, qy) ?? slice;
                    if (current.DeblockingDisabled || (partitions is not null && !partitions.CanFilter(qx, qy, px, py)))
                    {
                        continue;
                    }
                    int qp = (blocks.Qp(qx, qy) + blocks.Qp(px, py) + 1) >> 1;
                    int offset = 2 + current.TcOffset;
                    int chroma = sequence.ChromaFormat;
                    int tcCb = DeblockingThresholds.Tc(QuantizationMath.Chroma(qp + cbQpOffset, chroma) + offset, depth);
                    int tcCr = DeblockingThresholds.Tc(QuantizationMath.Chroma(qp + crQpOffset, chroma) + offset, depth);
                    if ((tcCb | tcCr) == 0) { continue; }

                    for (int k = 0; k < 4; k++)
                    {
                        int lineX = x + k * alongX;
                        int lineY = y + k * alongY;
                        int lumaX = lineX * scaleX;
                        int lumaY = lineY * scaleY;
                        bool writeP = !blocks.LoopFilterDisabled(lumaX - acrossX, lumaY - acrossY);
                        bool writeQ = !blocks.LoopFilterDisabled(lumaX, lumaY);
                        if (!writeP && !writeQ) { continue; }
                        if (tcCb != 0)
                        {
                            FilterChromaLine<TSample, TFormat>(cb, lineX, lineY, acrossX, acrossY, tcCb, depth, writeP, writeQ, samples);
                        }
                        if (tcCr != 0)
                        {
                            FilterChromaLine<TSample, TFormat>(cr, lineX, lineY, acrossX, acrossY, tcCr, depth, writeP, writeQ, samples);
                        }
                    }
                }
            }
        }

        private static void FilterChromaLine<TSample, TFormat>(SamplePlaneView<TSample> plane, int x, int y,
            int acrossX, int acrossY, int tc, int depth, bool writeP, bool writeQ, Span<int> samples)
            where TSample : unmanaged
            where TFormat : struct, ISampleFormat<TSample>
        {
            for (int i = 0; i < samples.Length; i++)
            {
                int offset = i - 2;
                samples[i] = default(TFormat).Read(plane.Row(y + offset * acrossY)[x + offset * acrossX]);
            }
            DeblockingKernel.Chroma(samples, tc, depth, writeP, writeQ);
            if (writeP) { plane.Row(y - acrossY)[x - acrossX] = default(TFormat).Write(samples[1]); }
            if (writeQ) { plane.Row(y)[x] = default(TFormat).Write(samples[2]); }
        }
    }
}
