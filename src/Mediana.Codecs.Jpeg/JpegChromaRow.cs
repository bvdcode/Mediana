// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Jpeg
{
    internal readonly ref struct JpegChromaRow
    {
        private readonly ReadOnlySpan<byte> primary;
        private readonly ReadOnlySpan<byte> adjacent;

        public JpegChromaRow(JpegComponent component, int row, bool subsampled)
        {
            int center = subsampled ? row / 2 : row;
            int neighbor = subsampled
                ? Math.Clamp(center + ((row & 1) == 0 ? -1 : 1), 0, component.SampleHeight - 1)
                : center;
            primary = component.Samples.Span.Slice(center * component.SampleStride, component.SampleWidth);
            adjacent = component.Samples.Span.Slice(neighbor * component.SampleStride, component.SampleWidth);
        }

        // Keeping four times the vertical value delays rounding until both axes are reconstructed.
        public int WeightedSample(int column) => 3 * primary[column] + adjacent[column];

        // Adjacent pairs receive 1:3 and 3:1 horizontal weights before the vertical blend.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector256<ushort> InterpolateSixteen(int left)
        {
            Vector256<ushort> main = InterpolateHorizontal(primary, left);
            Vector256<ushort> other = InterpolateHorizontal(adjacent, left);
            return (main * 3 + other + Vector256.Create((ushort)8)) >> 4;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<ushort> InterpolateHorizontal(ReadOnlySpan<byte> row, int left)
        {
            Vector128<byte> first = Vector128.Create((byte)0, 1, 1, 2, 1, 2, 2, 3, 2, 3, 3, 4, 3, 4, 4, 5);
            Vector256<byte> pairs = Vector256.Create(first, first + Vector128.Create((byte)4));
            Vector128<byte> samples = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(row), (nuint)left);
            Vector256<byte> neighbors = Avx2.Shuffle(Vector256.Create(samples, samples), pairs);
            return Avx2.MultiplyAddAdjacent(neighbors, Vector256.Create(0x01030301).AsSByte()).AsUInt16();
        }

        public Vector128<ushort> WeightedSamples(int column)
        {
            Vector128<ushort> center = ReadSamples(primary, column);
            return 3 * center + ReadSamples(adjacent, column);
        }

        private static Vector128<ushort> ReadSamples(ReadOnlySpan<byte> row, int column) =>
            Vector128.WidenLower(Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(row), (nuint)column).ToVector128());
    }
}
