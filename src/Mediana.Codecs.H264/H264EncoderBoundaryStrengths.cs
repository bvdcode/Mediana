// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static class H264EncoderBoundaryStrengths
    {
        private static Vector128<byte> LaneBits => Vector128.Create((byte)1, 2, 4, 8, 16, 32, 64, 128,
            1, 2, 4, 8, 16, 32, 64, 128);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static H264EncoderBoundaryBlock Read(ReadOnlySpan<byte> modes, ReadOnlySpan<byte> counts,
            H264StoredMotion motion, int first, int stride)
        {
            if (modes[first] != H264Picture.InterMode)
            {
                return new(0, 0, 0, true);
            }
            Vector128<uint> raster = Vector128.Create(MemoryMarshal.Read<uint>(counts[first..]),
                MemoryMarshal.Read<uint>(counts[(first + stride)..]),
                MemoryMarshal.Read<uint>(counts[(first + 2 * stride)..]),
                MemoryMarshal.Read<uint>(counts[(first + 3 * stride)..]));
            ushort residuals = (ushort)~Vector128.Equals(raster.AsByte(), Vector128<byte>.Zero).ExtractMostSignificantBits();
            (int motionX, int motionY) = motion.Read(first);
            return new(residuals, motionX, motionY, false);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<byte> Build(H264EncoderBoundaryBlock current, H264EncoderBoundaryBlock neighbour,
            bool vertical, bool available)
        {
            uint interior = current.Residuals;
            uint border = neighbour.Residuals;
            if (vertical)
            {
                interior = Transpose(interior);
                border = Transpose(border);
            }
            uint grid = interior | ((interior << 4) & 0xfff0u) | (border >> 12);
            Vector128<byte> strengths = current.Intra ? Vector128.Create((byte)3) : Expand(grid);
            uint exterior = 0;
            if (available)
            {
                if (current.Intra || neighbour.Intra)
                {
                    exterior = 0x04040404u;
                }
                else
                {
                    exterior = strengths.AsUInt32().GetElement(0);
                    if (Math.Abs((long)current.MotionX - neighbour.MotionX) >= 4 ||
                        Math.Abs((long)current.MotionY - neighbour.MotionY) >= 4)
                    {
                        exterior |= (exterior >> 1) ^ 0x01010101u;
                    }
                }
            }
            return strengths.AsUInt32().WithElement(0, exterior).AsByte();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<byte> Expand(uint mask)
        {
            Vector128<byte> repeated = Vector128.Create(Vector64.Create((byte)mask), Vector64.Create((byte)(mask >> 8)));
            Vector128<byte> selected = Vector128.Equals(repeated & LaneBits, Vector128<byte>.Zero);
            return Vector128.AndNot(Vector128.Create((byte)2), selected);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Transpose(uint bits)
        {
            uint exchange = (bits ^ (bits >> 3)) & 0x0a0au;
            bits ^= exchange ^ (exchange << 3);
            exchange = (bits ^ (bits >> 6)) & 0x00ccu;
            return bits ^ exchange ^ (exchange << 6);
        }
    }
}
