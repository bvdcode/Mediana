// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Models.Mesh
{
    internal class StepMeshBuilder(StepReaderOptions limits, double millimetres)
    {
        private readonly List<Vector3> _vertices = [];
        private readonly List<int> _indices = [];
        private readonly List<Vector3> _normals = [];

        internal Vector3 Position(int index) => _vertices[index];
        internal int VertexCount => _vertices.Count;

        internal int AddPosition(double x, double y, double z) => AddPosition(ScalePoint(x, y, z));

        internal Vector3 ScalePoint(double x, double y, double z)
        {
            Vector3 point = new((float)(x * millimetres), (float)(y * millimetres), (float)(z * millimetres));
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
            {
                throw new InvalidDataException("STEP position exceeds the finite preview coordinate range.");
            }
            return point;
        }

        internal int AddPosition(Vector3 point)
        {
            if (_vertices.Count == limits.MaxVertexCount) { throw new InvalidDataException("STEP exceeds MaxVertexCount."); }
            _vertices.Add(point);
            return _vertices.Count - 1;
        }

        internal void AddTriangle(int a, int b, int c, Vector3 normalA = default, Vector3 normalB = default, Vector3 normalC = default)
        {
            if (a == b || b == c || a == c) { return; }
            if (_indices.Count / 3 == limits.MaxTriangleCount) { throw new InvalidDataException("STEP exceeds MaxTriangleCount."); }
            _indices.Add(a);
            _indices.Add(b);
            _indices.Add(c);
            if (_normals.Count == 0 && normalA == Vector3.Zero && normalB == Vector3.Zero && normalC == Vector3.Zero) { return; }
            _normals.EnsureCapacity(_indices.Count);
            while (_normals.Count < _indices.Count - 3) { _normals.Add(Vector3.Zero); }
            _normals.Add(normalA);
            _normals.Add(normalB);
            _normals.Add(normalC);
        }

        internal TriangleMesh Build()
        {
            if (_indices.Count == 0) { throw new InvalidDataException("STEP part contains no usable triangles."); }
            return TriangleMesh.Own(_vertices.ToArray(), _indices.ToArray(), _normals.ToArray());
        }
    }
}
