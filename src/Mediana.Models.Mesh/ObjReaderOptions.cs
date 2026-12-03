// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;
namespace Mediana.Models.Mesh
{
    /// <summary>Bounds OBJ input size, geometry allocation, and polygon triangulation work.</summary>
    public class ObjReaderOptions
    {
        /// <summary>Gets the maximum source length in bytes.</summary>
        public int MaxInputBytes { get; init; } = Array.MaxLength;

        /// <summary>Gets the maximum number of position, texture, or normal records of each kind.</summary>
        public int MaxVertexCount { get; init; } = int.MaxValue;

        /// <summary>Gets the maximum number of triangles after polygon triangulation.</summary>
        public int MaxTriangleCount { get; init; } = Array.MaxLength / 3;

        /// <summary>Gets the maximum number of corners in one polygon.</summary>
        public int MaxFaceVertexCount { get; init; } = int.MaxValue;

        internal void Validate()
        {
            System.ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxVertexCount);
            System.ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTriangleCount);
            System.ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxTriangleCount, System.Array.MaxLength / 3);
            System.ArgumentOutOfRangeException.ThrowIfLessThan(MaxFaceVertexCount, 3);
        }
    }
}
