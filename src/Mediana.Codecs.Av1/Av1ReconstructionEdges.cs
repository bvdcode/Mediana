// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly ref struct Av1ReconstructionEdges(Span<byte> storage, Av1SequenceHeader sequence)
    {
        private const int Superblock = 64;
        private readonly Span<byte> samples = storage;

        internal Span<byte> Top(int plane, int x, int width) => samples.Slice(Offset(plane) + x, width);

        internal Span<byte> Left(int plane, int y, int height)
        {
            int rows = Superblock >> sequence.PlaneShiftY(plane);
            return samples.Slice(Offset(plane) + sequence.PlaneWidth(plane) + (y & (rows - 1)), height);
        }

        private int Offset(int plane) => plane == 0 ? 0 :
            sequence.CodedWidth + Superblock + (plane - 1) * (sequence.PlaneWidth(1) + (Superblock >> 1));

        internal static int Size(Av1SequenceHeader sequence) => (sequence.CodedWidth + Superblock) * (sequence.Monochrome ? 1 : 2);
    }
}
