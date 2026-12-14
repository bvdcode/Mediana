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
        internal static Turntable Preview => new(PreviewSize, PreviewSamplesPerAxis, DefaultWorkers);

        private static readonly Quaternion Start = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);

        internal MeshRenderOptions Frame(int index, int count) => new()
        {
            Width = Size,
            Height = Size,
            Supersampling = SamplesPerAxis,
            ShadowMapSize = ShadowSize,
            Shadows = true,
            AmbientOcclusion = true,
            MaximumDegreeOfParallelism = RowWorkers,
            Framing = MeshFraming.BoundingSphere,
            ModelRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Tau * index / count) * Start
        };
    }
}
