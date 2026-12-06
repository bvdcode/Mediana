// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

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

        public Vector128<ushort> WeightedSamples(int column)
        {
            Vector128<ushort> center = ReadSamples(primary, column);
            return 3 * center + ReadSamples(adjacent, column);
        }

        private static Vector128<ushort> ReadSamples(ReadOnlySpan<byte> row, int column) =>
            Vector128.WidenLower(Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(row), (nuint)column).ToVector128());
    }
}
