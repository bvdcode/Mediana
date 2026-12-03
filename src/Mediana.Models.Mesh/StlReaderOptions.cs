// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;
using System;

namespace Mediana.Models.Mesh
{
    /// <summary>Limits the resources used to import STL files.</summary>
    public class StlReaderOptions
    {
        /// <summary>Gets the maximum input length in bytes.</summary>
        public int MaxInputBytes { get; init; } = Array.MaxLength;

        /// <summary>Gets the maximum triangle count.</summary>
        public int MaxTriangleCount { get; init; } = Array.MaxLength / 3;

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxInputBytes);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxInputBytes, Array.MaxLength);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTriangleCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxTriangleCount, Array.MaxLength / 3);
        }
    }
}
