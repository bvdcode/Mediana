// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Processing
{
    internal interface IYuvDecodeMatrix
    {
        static abstract bool ProducesLinearRgb { get; }

        (double Red, double Green, double Blue) Convert(double luma, double cb, double cr);
    }
}
