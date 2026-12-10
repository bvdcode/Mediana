// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Transforms
{
    internal static class ByteTranspose8x8
    {
        internal const int Size = 8;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void ReadColumns(ReadOnlySpan<byte> pixels, int position, int stride,
            out Vector128<byte> first, out Vector128<byte> second, out Vector128<byte> third, out Vector128<byte> fourth)
        {
            ref byte rows = ref MemoryMarshal.GetReference(pixels.Slice(position, (Size - 1) * stride + Size));
            first = Vector128.Create(Vector64.LoadUnsafe(ref rows), Vector64.LoadUnsafe(ref rows, (nuint)(4 * stride)));
            second = Vector128.Create(Vector64.LoadUnsafe(ref rows, (nuint)stride), Vector64.LoadUnsafe(ref rows, (nuint)(5 * stride)));
            third = Vector128.Create(Vector64.LoadUnsafe(ref rows, (nuint)(2 * stride)), Vector64.LoadUnsafe(ref rows, (nuint)(6 * stride)));
            fourth = Vector128.Create(Vector64.LoadUnsafe(ref rows, (nuint)(3 * stride)), Vector64.LoadUnsafe(ref rows, (nuint)(7 * stride)));
            Transpose(ref first, ref second, ref third, ref fourth);
        }

        /// <summary>Stores columns grouped as 0/4, 1/5, 2/6 and 3/7 back into eight strided rows.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void WriteColumns(Span<byte> pixels, int position, int stride,
            Vector128<byte> first, Vector128<byte> second, Vector128<byte> third, Vector128<byte> fourth)
        {
            ref byte rows = ref MemoryMarshal.GetReference(pixels.Slice(position, (Size - 1) * stride + Size));
            Transpose(ref first, ref second, ref third, ref fourth);
            first.GetLower().StoreUnsafe(ref rows);
            first.GetUpper().StoreUnsafe(ref rows, (nuint)stride);
            second.GetLower().StoreUnsafe(ref rows, (nuint)(2 * stride));
            second.GetUpper().StoreUnsafe(ref rows, (nuint)(3 * stride));
            third.GetLower().StoreUnsafe(ref rows, (nuint)(4 * stride));
            third.GetUpper().StoreUnsafe(ref rows, (nuint)(5 * stride));
            fourth.GetLower().StoreUnsafe(ref rows, (nuint)(6 * stride));
            fourth.GetUpper().StoreUnsafe(ref rows, (nuint)(7 * stride));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Transpose(ref Vector128<byte> first, ref Vector128<byte> second,
            ref Vector128<byte> third, ref Vector128<byte> fourth)
        {
            Vector128<ushort> topLeft = Sse2.UnpackLow(first, second).AsUInt16();
            Vector128<ushort> bottomLeft = Sse2.UnpackHigh(first, second).AsUInt16();
            Vector128<ushort> topRight = Sse2.UnpackLow(third, fourth).AsUInt16();
            Vector128<ushort> bottomRight = Sse2.UnpackHigh(third, fourth).AsUInt16();
            Vector128<uint> upper = Sse2.UnpackLow(topLeft, topRight).AsUInt32();
            Vector128<uint> lower = Sse2.UnpackHigh(topLeft, topRight).AsUInt32();
            Vector128<uint> upperBottom = Sse2.UnpackLow(bottomLeft, bottomRight).AsUInt32();
            Vector128<uint> lowerBottom = Sse2.UnpackHigh(bottomLeft, bottomRight).AsUInt32();
            first = Sse2.UnpackLow(upper, upperBottom).AsByte();
            second = Sse2.UnpackHigh(upper, upperBottom).AsByte();
            third = Sse2.UnpackLow(lower, lowerBottom).AsByte();
            fourth = Sse2.UnpackHigh(lower, lowerBottom).AsByte();
        }
    }
}
