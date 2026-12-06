// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1.Tests
{
    internal static class Av1FixturePlanes
    {
        internal static byte[] FromTight420(ReadOnlySpan<byte> source, Av1SequenceHeader geometry)
        {
            byte[] padded = new byte[geometry.SampleCount];
            int sourceOffset = 0;
            for (int plane = 0; plane < 3; plane++)
            {
                int shift = geometry.PlaneShift(plane);
                int width = geometry.Width >> shift;
                int height = geometry.Height >> shift;
                int offset = geometry.PlaneOffset(plane);
                int stride = geometry.PlaneStride(plane);
                for (int row = 0; row < height; row++)
                {
                    source.Slice(sourceOffset, width).CopyTo(padded.AsSpan(offset + row * stride, width));
                    sourceOffset += width;
                }
            }
            return padded;
        }
    }
}
