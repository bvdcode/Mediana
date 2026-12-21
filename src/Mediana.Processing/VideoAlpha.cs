// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;

namespace Mediana.Processing
{
    internal readonly struct VideoAlpha(int depth)
    {
        internal int Maximum { get; } = (1 << depth) - 1;

        internal int Read(ReadOnlySpan<byte> row, int x)
        {
            int sample = Maximum == byte.MaxValue ? row[x] : MemoryMarshal.Cast<byte, ushort>(row)[x];
            if (sample > Maximum)
            {
                throw new InvalidDataException("The alpha sample exceeds its declared precision.");
            }
            return sample;
        }
    }
}
