// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Documents.Pdf
{
    internal static class PdfTransform
    {
        internal static float Coordinate(double value)
        {
            if (!double.IsFinite(value) || value < -1e15 || value > 1e15) { throw new InvalidDataException("PDF coordinate is too large."); }
            return (float)value;
        }

        internal static Matrix3x2 Read(PdfStorage storage, PdfValue value, CancellationToken token)
        {
            PdfValue[] items = storage.Resolve(value, token).Items;
            if (items.Length != 6) { throw new InvalidDataException("Invalid PDF transformation matrix."); }
            float At(int index) => Coordinate(storage.Resolve(items[index], token).Numeric());
            return new(At(0), At(1), At(2), At(3), At(4), At(5));
        }
    }
}
