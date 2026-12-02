// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static class H264DeblockingGrid
    {
        private static Vector128<byte> LaneBits => Vector128.Create((byte)1, 2, 4, 8, 16, 32, 64, 128,
            1, 2, 4, 8, 16, 32, 64, 128);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<byte> Expand(uint mask)
        {
            Vector128<byte> repeated = Vector128.Create(Vector64.Create((byte)mask), Vector64.Create((byte)(mask >> 8)));
            return Vector128.Equals(repeated & LaneBits, LaneBits);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Transpose(uint bits)
        {
            uint exchange = (bits ^ (bits >> 3)) & 0x0a0au;
            bits ^= exchange ^ (exchange << 3);
            exchange = (bits ^ (bits >> 6)) & 0x00ccu;
            return bits ^ exchange ^ (exchange << 6);
        }
    }
}
