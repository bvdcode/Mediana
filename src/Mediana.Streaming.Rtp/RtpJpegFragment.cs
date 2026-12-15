// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mediana.Streaming.Rtp
{
    internal static class RtpJpegFragment
    {
        // Include one lookahead byte to catch an EOI split across two fragments.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Copy(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            int stride = Vector<byte>.Count * 2;
            if (source.Length != destination.Length + 1)
            {
                throw new ArgumentException("Invalid JPEG fragment extent.", nameof(source));
            }
            if (!Vector.IsHardwareAccelerated || destination.Length < stride)
            {
                if (source.IndexOf((ReadOnlySpan<byte>)[0xff, 0xd9]) >= 0)
                {
                    ThrowEarlyEnd();
                }
                source[..^1].CopyTo(destination);
                return;
            }
            ref byte start = ref MemoryMarshal.GetReference(source);
            ref byte target = ref MemoryMarshal.GetReference(destination);
            nuint last = (nuint)(destination.Length - stride);
            Vector<ushort> markers = Vector<ushort>.Zero;
            nuint i = 0;
            for (; i + (nuint)stride < last; i += (nuint)(2 * stride))
            {
                Vector<ushort> first = CopyPair(ref start, ref target, i);
                Vector<ushort> second = CopyPair(ref start, ref target, i + (nuint)stride);
                markers |= first | second;
            }
            if (i < last)
            {
                markers |= CopyPair(ref start, ref target, i);
            }
            markers |= CopyPair(ref start, ref target, last);
            if (markers != Vector<ushort>.Zero)
            {
                ThrowEarlyEnd();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<ushort> CopyPair(ref byte start, ref byte target, nuint offset)
        {
            Vector<ushort> a = CopyBlock(ref start, ref target, offset);
            Vector<ushort> b = CopyBlock(ref start, ref target, offset + (nuint)Vector<byte>.Count);
            return a | b;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<ushort> CopyBlock(ref byte start, ref byte target, nuint offset)
        {
            // Overlapping 16-bit comparisons cover markers on both byte alignments.
            Vector<ushort> eoi = new(BitConverter.IsLittleEndian ? (ushort)0xd9ff : (ushort)0xffd9);
            Vector<byte> bytes = Vector.LoadUnsafe(ref start, offset);
            Vector<ushort> odd = Vector.AsVectorUInt16(Vector.LoadUnsafe(ref start, offset + 1));
            bytes.StoreUnsafe(ref target, offset);
            return Vector.Equals(Vector.AsVectorUInt16(bytes), eoi) | Vector.Equals(odd, eoi);
        }

        private static void ThrowEarlyEnd() => throw new InvalidDataException("Unexpected EOI before the end of the JPEG scan.");
    }
}
