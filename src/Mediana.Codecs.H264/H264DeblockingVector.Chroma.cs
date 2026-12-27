// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264DeblockingVector
    {
        internal static void Chroma16Vertical(Span<byte> pixels, int position, int stride, uint groups,
            in H264DeblockingThresholds thresholds)
        {
            if (TryApplyVerticalChroma16(pixels, position, stride, groups, thresholds))
            {
                return;
            }
            // Each 4:2:2 vertical strength covers two pairs of chroma samples.
            Vector128<byte> packed = Vector128.CreateScalar(groups).AsByte();
            Vector128<uint> pairs = Sse2.UnpackLow(packed, packed).AsUInt32();
            if ((groups & 0xffff) != 0)
            {
                Chroma8(pixels, position, stride, true, pairs.GetElement(0), thresholds);
            }
            if ((groups >> 16) != 0)
            {
                Chroma8(pixels, position + 8 * stride, stride, true, pairs.GetElement(1), thresholds);
            }
        }

        internal static void Chroma8(Span<byte> pixels, int position, int stride, bool vertical, uint groups,
            in H264DeblockingThresholds thresholds)
        {
            Vector128<byte> packedStrengths = Vector128.CreateScalar(groups).AsByte();
            Vector128<byte> strengths = Sse2.UnpackLow(packedStrengths, packedStrengths);

            uint packedClipping = (uint)thresholds.First << 8 | (uint)thresholds.Second << 16 | (uint)thresholds.Third << 24;
            Vector128<byte> clipping = Ssse3.Shuffle(Vector128.CreateScalar(packedClipping).AsByte(), strengths);
            H264DeblockingSamples samples = ReadChroma(pixels, position, stride, vertical);
            if (Filter(ref samples, Vector128.WidenLower(strengths).AsInt16(),
                Vector128.WidenLower(clipping).AsInt16(), thresholds, chroma: true))
            {
                WriteChroma(pixels, position, stride, vertical, samples);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static H264DeblockingSamples ReadChroma(ReadOnlySpan<byte> pixels, int position, int stride, bool vertical)
        {
            if (!vertical)
            {
                return new()
                {
                    P1 = Read8(pixels, position - 2 * stride),
                    P0 = Read8(pixels, position - stride),
                    Q0 = Read8(pixels, position),
                    Q1 = Read8(pixels, position + stride)
                };
            }
            ReadOnlySpan<byte> rows = pixels[(position - 2)..];
            Vector128<byte> order = Vector128.Create((byte)0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15);
            Vector128<uint> top = Ssse3.Shuffle(H264BlockRows.Read4x4(rows, stride), order).AsUInt32();
            Vector128<uint> bottom = Ssse3.Shuffle(H264BlockRows.Read4x4(rows[(4 * stride)..], stride), order).AsUInt32();
            Vector128<byte> p = Sse2.UnpackLow(top, bottom).AsByte();
            Vector128<byte> q = Sse2.UnpackHigh(top, bottom).AsByte();
            return new()
            {
                P1 = Vector128.WidenLower(p).AsInt16(),
                P0 = Vector128.WidenUpper(p).AsInt16(),
                Q0 = Vector128.WidenLower(q).AsInt16(),
                Q1 = Vector128.WidenUpper(q).AsInt16()
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteChroma(Span<byte> pixels, int position, int stride, bool vertical, in H264DeblockingSamples samples)
        {
            if (!vertical)
            {
                Write8(pixels, position - stride, samples.P0);
                Write8(pixels, position, samples.Q0);
                return;
            }
            Vector128<byte> packed = Sse2.PackUnsignedSaturate(samples.P0, samples.Q0);
            Vector128<ushort> pairs = Sse2.UnpackLow(packed, Sse2.ShiftRightLogical128BitLane(packed, 8)).AsUInt16();
            ref byte first = ref MemoryMarshal.GetReference(pixels.Slice(position - 1, checked(stride * 7 + 2)));
            Unsafe.WriteUnaligned(ref first, pairs.GetElement(0));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, stride), pairs.GetElement(1));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, 2 * stride), pairs.GetElement(2));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, 3 * stride), pairs.GetElement(3));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, 4 * stride), pairs.GetElement(4));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, 5 * stride), pairs.GetElement(5));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, 6 * stride), pairs.GetElement(6));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, 7 * stride), pairs.GetElement(7));
        }
    }
}
