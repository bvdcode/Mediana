// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal readonly ref struct H264RasterMotion(int width, int height, int firstMacroblock,
        ReadOnlySpan<byte> modes, ReadOnlySpan<byte> indices, H264StoredMotion vectors)
    {
        private readonly ReadOnlySpan<byte> storedModes = modes;
        private readonly ReadOnlySpan<byte> storedIndices = indices;
        private readonly H264StoredMotion storedVectors = vectors;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public H264MotionSample At(int x, int y)
        {
            if ((uint)x >= (uint)width || (uint)y >= (uint)height ||
                (firstMacroblock != 0 && (y >> 4) * (width >> 4) + (x >> 4) < firstMacroblock))
            {
                return new H264MotionSample(false, -1, 0, 0);
            }

            int index = (y >> 2) * (width >> 2) + (x >> 2);
            byte mode = storedModes[index];
            if (mode == byte.MaxValue)
            {
                return new H264MotionSample(false, -1, 0, 0);
            }
            int reference = storedIndices[index];
            if ((mode & 127) != H264Picture.InterMode || reference == byte.MaxValue)
            {
                return new H264MotionSample(true, -1, 0, 0);
            }
            (int dx, int dy) = storedVectors.Read(index);
            return new H264MotionSample(true, reference, dx, dy);
        }
    }
}
