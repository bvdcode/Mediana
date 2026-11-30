// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Models.Mesh
{
    internal readonly record struct StepSweepEdge(Vector2 Low, Vector2 High, int LowIndex, int HighIndex)
    {
        internal double Fraction(double height) => (height - Low.Y) / ((double)High.Y - Low.Y);

        internal double X(double height) => Low.X + (Fraction(height) * ((double)High.X - Low.X));
    }
}
