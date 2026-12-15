// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Processing
{
    internal static class InterleavedChroma
    {
        internal static void Split(ReadOnlySpan<byte> pairs, Span<byte> first, Span<byte> second)
        {
            int x = 0;
            if (Vector.IsHardwareAccelerated && BitConverter.IsLittleEndian)
            {
                ReadOnlySpan<ushort> words = MemoryMarshal.Cast<byte, ushort>(pairs);
                for (; x <= first.Length - Vector<byte>.Count; x += Vector<byte>.Count)
                {
                    Vector<ushort> a = new(words[x..]);
                    Vector<ushort> b = new(words[(x + Vector<ushort>.Count)..]);
                    Vector.Narrow(a, b).CopyTo(first[x..]);
                    Vector.Narrow(a >> 8, b >> 8).CopyTo(second[x..]);
                }
            }
            for (; x < first.Length; x++)
            {
                first[x] = pairs[2 * x];
                second[x] = pairs[2 * x + 1];
            }
        }

        internal static void Join(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second, Span<byte> pairs)
        {
            int x = 0;
            if (Vector.IsHardwareAccelerated && BitConverter.IsLittleEndian)
            {
                Span<ushort> words = MemoryMarshal.Cast<byte, ushort>(pairs);
                for (; x <= first.Length - Vector<byte>.Count; x += Vector<byte>.Count)
                {
                    Vector.Widen(new Vector<byte>(first[x..]), out Vector<ushort> a, out Vector<ushort> b);
                    Vector.Widen(new Vector<byte>(second[x..]), out Vector<ushort> c, out Vector<ushort> d);
                    (a | (c << 8)).CopyTo(words[x..]);
                    (b | (d << 8)).CopyTo(words[(x + Vector<ushort>.Count)..]);
                }
            }
            for (; x < first.Length; x++)
            {
                pairs[2 * x] = first[x];
                pairs[2 * x + 1] = second[x];
            }
        }
    }
}
