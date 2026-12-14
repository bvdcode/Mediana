// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Models.Mesh
{
    /// <summary>Controls how an orthographic view fits the mesh into the image.</summary>
    public enum MeshFraming
    {
        /// <summary>Center and fit the projected vertices for the current pose.</summary>
        ProjectedBounds,

        /// <summary>Fit the sphere around the rotation pivot to keep the pivot and scale fixed across poses.</summary>
        BoundingSphere
    }
}
