// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly ref struct H264DeblockingTable(ReadOnlySpan<byte> quantizers,
        ReadOnlySpan<H264DeblockingThresholds> thresholds, ReadOnlySpan<ushort> chromaQps)
    {
        private readonly ReadOnlySpan<byte> quantizers = quantizers;
        private readonly ReadOnlySpan<ushort> chromaQps = chromaQps;

        public ReadOnlySpan<H264DeblockingThresholds> Thresholds { get; } = thresholds;

        public int Quantizer(int plane, int address)
        {
            int qp = quantizers[address];
            return plane switch
            {
                0 => qp,
                1 => chromaQps[qp] & 255,
                2 => chromaQps[qp] >> 8,
                _ => throw new ArgumentOutOfRangeException(nameof(plane))
            };
        }

        public H264DeblockingThresholds Boundary(int plane, int previous, int current) =>
            Thresholds[(Quantizer(plane, previous) + Quantizer(plane, current) + 1) >> 1];
    }
}
