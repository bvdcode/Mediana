// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Images.Dicom
{
    internal readonly ref struct DicomElement(uint tag, int offset, ReadOnlySpan<byte> value)
    {
        public uint Tag { get; } = tag;
        public int Offset { get; } = offset;
        public ReadOnlySpan<byte> Value { get; } = value;
    }
}
