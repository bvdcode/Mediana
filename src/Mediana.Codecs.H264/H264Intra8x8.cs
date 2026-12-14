// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal readonly ref struct H264Intra8x8
    {
        private readonly Span<byte> pixels;
        private readonly int origin;
        private readonly int stride;
        private readonly int maximum;
        private readonly int above;
        private readonly bool corner;
        private readonly bool upperLeft;
        private readonly bool lowerLeft;
        private readonly bool lowerCorner;

        public H264Intra8x8(H264Picture picture, int plane, int x, int y, bool constrained)
        {
            pixels = picture.Plane(plane);
            maximum = picture.MaximumSample;
            H264MappedIntraEdges edges = new(picture, plane, x, y, constrained);
            origin = edges.Position;
            stride = edges.Pitch;
            above = edges.TopMask8x8();
            corner = edges.CanRead(-1, -1, 1);
            upperLeft = edges.CanRead(-1, 0, 8);
            lowerLeft = edges.CanRead(-1, 8, 8);
            lowerCorner = upperLeft || edges.CanRead(-1, 7, 1);
        }

        public void Predict(int index, int mode, scoped Span<byte> prediction, int delta = 0)
        {
            if (maximum == byte.MaxValue)
            {
                Predict<byte>(index, mode, pixels, prediction, delta);
            }
            else
            {
                Predict<ushort>(index, mode, MemoryMarshal.Cast<byte, ushort>(pixels),
                    MemoryMarshal.Cast<byte, ushort>(prediction), delta);
            }
        }

        private void Predict<TSample>(int index, int mode, Span<TSample> plane, scoped Span<TSample> prediction, int delta)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            int position = origin + (index & 1) * 8 + (index >> 1) * 8 * stride;
            int start = position - stride;
            // Bits represent four-sample groups. The bottom pair sees the two reconstructed blocks above it.
            (int groups, bool hasLeft, bool hasCorner) = index switch
            {
                0 => (above, upperLeft, corner),
                1 => (above >> 2, true, (above & 2) != 0),
                2 => (0b1111, lowerLeft, lowerCorner),
                3 => (0b0011, true, true),
                _ => throw new ArgumentOutOfRangeException(nameof(index))
            };
            TSample? diagonal = hasCorner ? plane[start - 1] : null;
            Span<TSample> extension = stackalloc TSample[16];
            ReadOnlySpan<TSample> top = mode is 1 or 8 ? [] : ReadTop(plane, start, groups, extension);
            Span<TSample> left = stackalloc TSample[8];
            if (mode is not (0 or 3 or 7) && hasLeft)
            {
                for (int row = 0; row < 8; row++)
                {
                    left[row] = plane[position - 1 + row * stride];
                }
            }
            else
            {
                left = [];
            }
            if ((uint)mode > 2)
            {
                H264IntraPrediction<TSample>.Luma8x8(mode, top, left, diagonal, prediction, maximum);
                return;
            }

            Span<TSample> output = prediction.IsEmpty ? plane[position..] : prediction;
            int pitch = prediction.IsEmpty ? stride : 8;
            if (typeof(TSample) == typeof(byte) && H264SampleAverage.SupportsByteShuffle)
            {
                if (!H264IntraPrediction.IsLumaModeAvailable(mode, !top.IsEmpty, !left.IsEmpty, hasCorner))
                {
                    throw new InvalidDataException("An H.264 intra prediction references unavailable neighbours.");
                }
                byte? value = diagonal.HasValue ? byte.CreateTruncating(diagonal.Value) : null;
                H264PackedSimpleIntra8.Write(mode, MemoryMarshal.AsBytes(top), MemoryMarshal.AsBytes(left),
                    value, MemoryMarshal.AsBytes(output), pitch, delta);
            }
            else
            {
                H264IntraPrediction<TSample>.WriteSimple8x8(mode, top, left, diagonal, output, pitch, maximum, delta);
            }
        }

        private static ReadOnlySpan<TSample> ReadTop<TSample>(ReadOnlySpan<TSample> pixels, int start,
            int groups, Span<TSample> extension)
        {
            if ((groups & 0b0011) != 0b0011)
            {
                return [];
            }
            if ((groups & 0b1111) == 0b1111)
            {
                return pixels.Slice(start, 16);
            }
            pixels.Slice(start, 8).CopyTo(extension);
            for (int offset = 8; offset < 16; offset += 4)
            {
                Span<TSample> group = extension.Slice(offset, 4);
                if ((groups & (1 << (offset / 4))) != 0)
                {
                    pixels.Slice(start + offset, 4).CopyTo(group);
                }
                else
                {
                    group.Fill(extension[7]);
                }
            }
            return extension;
        }
    }
}
