// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Documents.Pdf
{
    internal record PdfTilingPattern(IPdfDrawCommand[] Commands, Matrix3x2 Matrix, double X, double Y, double Width, double Height,
        double StepX, double StepY);
}
