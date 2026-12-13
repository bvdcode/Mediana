// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Models.Mesh;
using System.Numerics;

namespace Mediana.MeshBenchmarks
{
    internal readonly record struct Turntable(int Size, int SamplesPerAxis, int RowWorkers)
    {
        internal const int PreviewSize = 384;
        internal const int PreviewSamplesPerAxis = 1;
        internal const int DefaultWorkers = -1;
        internal const int ShadowSize = 512;

        private static readonly Quaternion Upright = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);

        internal MeshRenderOptions Frame(float turn) => new()
        {
            Width = Size,
            Height = Size,
            Supersampling = SamplesPerAxis,
            ShadowMapSize = ShadowSize,
            Shadows = true,
            AmbientOcclusion = true,
            MaximumDegreeOfParallelism = RowWorkers,
            ModelRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Tau * turn) * Upright
        };
    }
}
