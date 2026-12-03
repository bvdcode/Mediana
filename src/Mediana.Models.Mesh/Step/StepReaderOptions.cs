// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Models.Mesh
{
    /// <summary>Bounds STEP exchange structure and preview geometry.</summary>
    public class StepReaderOptions
    {
        /// <summary>Gets the maximum encoded input size in bytes.</summary>
        public int MaxInputBytes { get; init; } = Array.MaxLength;

        /// <summary>Gets the maximum number of entity instances in the DATA section.</summary>
        public int MaxEntityCount { get; init; } = int.MaxValue;

        /// <summary>Gets the maximum number of positions loaded into the preview mesh.</summary>
        public int MaxVertexCount { get; init; } = Array.MaxLength;

        /// <summary>Gets the maximum number of emitted triangles.</summary>
        public int MaxTriangleCount { get; init; } = Array.MaxLength / 3;

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxInputBytes);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxInputBytes, Array.MaxLength);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxEntityCount);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxVertexCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxVertexCount, Array.MaxLength);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTriangleCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxTriangleCount, Array.MaxLength / 3);
        }
    }
}
