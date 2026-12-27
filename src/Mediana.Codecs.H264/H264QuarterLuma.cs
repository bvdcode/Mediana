// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static class H264QuarterLuma
    {
        public const int Scale = 4;

        public static void Reduce(ReadOnlySpan<byte> samples, int width, int height, Span<byte> output,
            CancellationToken token)
        {
            for (int y = 0; y < height; y += Scale)
            {
                token.ThrowIfCancellationRequested();
                int destination = y / Scale * (width / Scale);
                int x = 0;
                if (Avx2.IsSupported)
                {
                    for (; x <= width - Vector256<byte>.Count; x += Vector256<byte>.Count)
                    {
                        ulong reduced = AverageEightGroups(samples, y * width + x, width);
                        Unsafe.WriteUnaligned(ref output[destination + x / Scale], reduced);
                    }
                }
                for (; x < width; x += 16)
                {
                    uint row = AverageFourGroups(samples, y * width + x, width);
                    Unsafe.WriteUnaligned(ref output[destination + x / Scale], row);
                }
            }
        }

        public static Vector128<byte> ReduceMacroblock(ReadOnlySpan<byte> samples) =>
            Vector128.Create(AverageFourGroups(samples, 0, 16), AverageFourGroups(samples, 64, 16),
                AverageFourGroups(samples, 128, 16), AverageFourGroups(samples, 192, 16)).AsByte();

        private static uint AverageFourGroups(ReadOnlySpan<byte> samples, int offset, int stride)
        {
            Vector128<uint> sum = SumGroups(samples, offset) + SumGroups(samples, offset + stride)
                + SumGroups(samples, offset + 2 * stride) + SumGroups(samples, offset + 3 * stride);
            Vector128<uint> rounded = (sum + Vector128.Create(8u)) >> 4;
            Vector128<ushort> words = Vector128.Narrow(rounded, Vector128<uint>.Zero);
            return Vector128.Narrow(words, Vector128<ushort>.Zero).AsUInt32().ToScalar();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong AverageEightGroups(ReadOnlySpan<byte> samples, int offset, int stride)
        {
            Vector256<uint> sum = SumGroupsOfFour(Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(samples), (nuint)offset))
                + SumGroupsOfFour(Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(samples), (nuint)(offset + stride)))
                + SumGroupsOfFour(Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(samples), (nuint)(offset + 2 * stride)))
                + SumGroupsOfFour(Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(samples), (nuint)(offset + 3 * stride)));
            Vector256<ushort> words = Vector256.Narrow((sum + Vector256.Create(8u)) >> 4, Vector256<uint>.Zero);
            return Vector128.Narrow(words.GetLower(), Vector128<ushort>.Zero).AsUInt64().ToScalar();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<uint> SumGroups(ReadOnlySpan<byte> samples, int offset)
        {
            Vector128<byte> row = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(samples), (nuint)offset);
            return SumGroupsOfFour(row);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> SumGroupsOfFour(Vector128<byte> row)
        {
            if (Ssse3.IsSupported)
            {
                Vector128<short> pairs = Ssse3.MultiplyAddAdjacent(row, Vector128<sbyte>.One);
                return Sse2.MultiplyAddAdjacent(pairs, Vector128<short>.One).AsUInt32();
            }
            Vector128<ushort> pairsOfBytes = row.AsUInt16();
            Vector128<uint> pairsOfSums = ((pairsOfBytes & Vector128.Create((ushort)255)) + (pairsOfBytes >> 8)).AsUInt32();
            return (pairsOfSums & Vector128.Create(65535u)) + (pairsOfSums >> 16);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<uint> SumGroupsOfFour(Vector256<byte> row)
        {
            Vector256<short> pairs = Avx2.MultiplyAddAdjacent(row, Vector256<sbyte>.One);
            return Avx2.MultiplyAddAdjacent(pairs, Vector256<short>.One).AsUInt32();
        }
    }
}
