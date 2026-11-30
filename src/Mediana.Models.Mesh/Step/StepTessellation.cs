// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Models.Mesh
{
    internal class StepTessellation(StepDocument part, StepMeshBuilder mesh, StepReaderOptions limits, CancellationToken token)
    {
        private readonly Dictionary<int, (int Start, int Count)> _coordinates = [];
        private readonly HashSet<int> _faces = [];

        internal void Read(int[] items)
        {
            foreach (int id in items)
            {
                token.ThrowIfCancellationRequested();
                StepEntity entity = part.Get(id);
                if (part.Is(entity, "TESSELLATED_SOLID"u8) || part.Is(entity, "TESSELLATED_SHELL"u8))
                {
                    StepSyntax args = part.Parameters(entity);
                    args.Require((byte)'(');
                    args.String();
                    args.Require((byte)',');
                    foreach (int face in args.References()) { ReadFaces(face); }
                    args.Require((byte)',');
                    if (!args.Take((byte)'$')) { part.Get(args.Reference()); }
                    args.Require((byte)')');
                }
                else
                {
                    ReadFaces(id);
                }
            }
        }

        private void ReadFaces(int id)
        {
            token.ThrowIfCancellationRequested();
            if (!_faces.Add(id)) { return; }
            StepEntity entity = part.Get(id);
            bool complex = part.Is(entity, "COMPLEX_TRIANGULATED_FACE"u8) || part.Is(entity, "COMPLEX_TRIANGULATED_SURFACE_SET"u8);
            bool face = part.Is(entity, "TRIANGULATED_FACE"u8) || part.Is(entity, "COMPLEX_TRIANGULATED_FACE"u8);
            if (!complex && !face && !part.Is(entity, "TRIANGULATED_SURFACE_SET"u8))
            {
                throw new NotSupportedException("STEP tessellated part contains an unsupported geometry item.");
            }
            StepSyntax args = part.Parameters(entity);
            args.Require((byte)'(');
            args.String();
            args.Require((byte)',');
            (int start, int count) = ReadCoordinates(args.Reference());
            args.Require((byte)',');
            int points = args.PositiveInteger();
            if (points > limits.MaxVertexCount) { throw args.Error("Tessellated point index exceeds MaxVertexCount."); }
            args.Require((byte)',');
            List<Vector3> normals = ReadNormals(ref args, points);
            args.Require((byte)',');
            if (face)
            {
                if (!args.Take((byte)'$')) { part.Get(args.Reference()); }
                args.Require((byte)',');
            }
            List<int> mapping = ReadMapping(ref args, count, points);
            args.Require((byte)',');
            bool hasTriangles = ReadTriangles(ref args, complex, fan: false, start, points, mapping, normals);
            if (complex)
            {
                args.Require((byte)',');
                hasTriangles |= ReadTriangles(ref args, complex, fan: true, start, points, mapping, normals);
            }
            args.Require((byte)')');
            if (!hasTriangles) { throw args.Error("Tessellated geometry must contain triangles."); }
        }

        private (int Start, int Count) ReadCoordinates(int id)
        {
            if (_coordinates.TryGetValue(id, out (int Start, int Count) coordinates)) { return coordinates; }
            StepSyntax args = part.Arguments(id, "COORDINATES_LIST"u8);
            args.String();
            args.Require((byte)',');
            int count = args.PositiveInteger();
            int start = mesh.VertexCount;
            if (count > limits.MaxVertexCount - start) { throw args.Error("Coordinate list exceeds MaxVertexCount."); }
            args.Require((byte)',');
            args.Require((byte)'(');
            for (int index = 0; index < count; index++)
            {
                token.ThrowIfCancellationRequested();
                if (index > 0) { args.Require((byte)','); }
                (double x, double y, double z) = args.Triple();
                mesh.AddPosition(x, y, z);
            }
            args.Require((byte)')');
            args.Require((byte)')');
            _coordinates.Add(id, (start, count));
            return (start, count);
        }

        private List<Vector3> ReadNormals(ref StepSyntax args, int points)
        {
            List<Vector3> normals = [];
            args.Require((byte)'(');
            if (args.Take((byte)')')) { return normals; }
            do
            {
                token.ThrowIfCancellationRequested();
                if (normals.Count == points) { throw args.Error("Too many tessellated normals."); }
                (double x, double y, double z) = args.Triple();
                Vector3 vector = new((float)x, (float)y, (float)z);
                float length = vector.LengthSquared();
                if (!float.IsFinite(length) || length <= 0) { throw args.Error("Invalid tessellated normal."); }
                normals.Add(Vector3.Normalize(vector));
            }
            while (args.Take((byte)','));
            args.Require((byte)')');
            if (normals.Count != 1 && normals.Count != points) { throw args.Error("Tessellated normals must be empty, shared or per point."); }
            return normals;
        }

        private List<int> ReadMapping(ref StepSyntax args, int count, int points)
        {
            List<int> mapping = [];
            args.Require((byte)'(');
            if (args.Take((byte)')'))
            {
                if (points != count) { throw args.Error("A point map is required when pnmax differs from the coordinate count."); }
                return mapping;
            }
            for (int i = 0; i < points; i++)
            {
                token.ThrowIfCancellationRequested();
                if (i > 0) { args.Require((byte)','); }
                mapping.Add(Index(ref args, count));
            }
            args.Require((byte)')');
            return mapping;
        }

        private bool ReadTriangles(ref StepSyntax args, bool complex, bool fan, int start, int points, List<int> mapping, List<Vector3> normals)
        {
            args.Require((byte)'(');
            if (args.Take((byte)')')) { return false; }
            do
            {
                args.Require((byte)'(');
                int a = Index(ref args, points);
                args.Require((byte)',');
                int b = Index(ref args, points);
                args.Require((byte)',');
                int c = Index(ref args, points);
                Add(a, b, c, start, mapping, normals);
                if (complex)
                {
                    bool swap = true;
                    while (args.Take((byte)','))
                    {
                        int next = Index(ref args, points);
                        if (fan)
                        {
                            Add(a, c, next, start, mapping, normals);
                        }
                        else
                        {
                            a = b;
                            b = c;
                            Add(swap ? b : a, swap ? a : b, next, start, mapping, normals);
                            swap = !swap;
                        }
                        c = next;
                    }
                }
                args.Require((byte)')');
            }
            while (args.Take((byte)','));
            args.Require((byte)')');
            return true;
        }

        private void Add(int a, int b, int c, int start, List<int> mapping, List<Vector3> normals)
        {
            token.ThrowIfCancellationRequested();
            int Vertex(int index) => start + (mapping.Count == 0 ? index : mapping[index]);
            Vector3 Normal(int index) => normals.Count switch
            {
                0 => Vector3.Zero,
                1 => normals[0],
                _ => normals[index]
            };
            mesh.AddTriangle(Vertex(a), Vertex(b), Vertex(c), Normal(a), Normal(b), Normal(c));
        }

        private static int Index(ref StepSyntax args, int limit)
        {
            int index = args.PositiveInteger() - 1;
            return index < limit ? index : throw args.Error("Tessellated index is outside its declared point range.");
        }
    }
}
