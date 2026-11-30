// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Models.Mesh
{
    internal class StepPlanarRegion(StepMeshBuilder mesh, Vector3 origin, Vector3 normal, CancellationToken token)
    {
        internal const float RelativeTolerance = 0.00002f;
        private const double IntersectionTolerance = 1e-10;

        internal void Triangulate(List<int[]> loops, int outer)
        {
            Vector3 first = mesh.Position(loops[0][0]);
            float scale = 0;
            foreach (int[] loop in loops)
            {
                foreach (int index in loop)
                {
                    Vector3 delta = mesh.Position(index) - first;
                    scale = Math.Max(scale, Math.Max(Math.Abs(delta.X), Math.Max(Math.Abs(delta.Y), Math.Abs(delta.Z))));
                }
            }
            if (scale <= 0 || !float.IsFinite(scale)) { throw new InvalidDataException("Invalid STEP planar face extent."); }

            Vector3 axis = Math.Abs(normal.Z) < 0.75f ? Vector3.UnitZ : Vector3.UnitX;
            Vector3 right = Vector3.Normalize(Vector3.Cross(axis, normal));
            Vector3 up = Vector3.Cross(normal, right);
            List<Vector2[]> rings = new(loops.Count);
            int positive = -1;
            for (int i = 0; i < loops.Count; i++)
            {
                Vector2[] ring = Project(loops[i], first, scale, right, up);
                double area = TwiceArea(ring);
                if (Math.Abs(area) <= IntersectionTolerance || (area > 0 && positive >= 0))
                {
                    throw new InvalidDataException("STEP planar face has degenerate or inconsistent bounds.");
                }
                if (area > 0) { positive = i; }
                rings.Add(ring);
            }
            if (positive < 0 || (outer >= 0 && outer != positive))
            {
                throw new InvalidDataException("STEP planar face has no consistently oriented outer bound.");
            }
            ValidateRings(rings, positive);

            if (loops.Count == 1)
            {
                int[] loop = loops[0];
                Vector3[] positions = Array.ConvertAll(loop, mesh.Position);
                List<int> indices = PolygonTriangulator.Triangulate(positions, token);
                for (int i = 0; i < indices.Count; i += 3)
                {
                    mesh.AddTriangle(loop[indices[i]], loop[indices[i + 1]], loop[indices[i + 2]], normal, normal, normal);
                }
            }
            else
            {
                new StepPlanarSweep(mesh, normal, token).Triangulate(loops, rings);
            }
        }

        private Vector2[] Project(int[] loop, Vector3 first, float scale, Vector3 right, Vector3 up)
        {
            Vector2[] ring = new Vector2[loop.Length];
            for (int i = 0; i < loop.Length; i++)
            {
                Vector3 point = mesh.Position(loop[i]);
                double distance = (((double)point.X - origin.X) * normal.X)
                    + (((double)point.Y - origin.Y) * normal.Y)
                    + (((double)point.Z - origin.Z) * normal.Z);
                if (Math.Abs(distance) > scale * RelativeTolerance)
                {
                    throw new InvalidDataException("STEP face vertices are outside the declared plane.");
                }
                Vector3 delta = (point - first) / scale;
                ring[i] = new(Vector3.Dot(delta, right), Vector3.Dot(delta, up));
                if (i > 0 && ring[i] == ring[i - 1]) { throw new InvalidDataException("STEP face has coincident edge endpoints."); }
            }
            if (ring[0] == ring[^1]) { throw new InvalidDataException("STEP face has coincident edge endpoints."); }
            return ring;
        }

        private void ValidateRings(List<Vector2[]> rings, int outer)
        {
            for (int i = 0; i < rings.Count; i++)
            {
                Vector2[] a = rings[i];
                for (int j = i; j < rings.Count; j++)
                {
                    token.ThrowIfCancellationRequested();
                    Vector2[] b = rings[j];
                    for (int x = 0; x < a.Length; x++)
                    {
                        int nextX = (x + 1) % a.Length;
                        for (int y = j == i ? x + 2 : 0; y < b.Length; y++)
                        {
                            int nextY = (y + 1) % b.Length;
                            if (j == i && nextY == x) { continue; }
                            if (Intersect(a[x], a[nextX], b[y], b[nextY]))
                            {
                                throw new InvalidDataException("STEP planar face has intersecting bounds.");
                            }
                        }
                    }
                    if (i != j && i != outer && j != outer && (Contains(a, b[0]) || Contains(b, a[0])))
                    {
                        throw new InvalidDataException("STEP planar face has nested holes.");
                    }
                }
                if (i != outer && !Contains(rings[outer], a[0]))
                {
                    throw new InvalidDataException("STEP face hole lies outside the outer bound.");
                }
            }
        }

        private static bool Intersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            double abC = Cross(a, b, c);
            double abD = Cross(a, b, d);
            double cdA = Cross(c, d, a);
            double cdB = Cross(c, d, b);
            return (abC * abD < 0 && cdA * cdB < 0)
                || (Math.Abs(abC) <= IntersectionTolerance && Between(c, a, b))
                || (Math.Abs(abD) <= IntersectionTolerance && Between(d, a, b))
                || (Math.Abs(cdA) <= IntersectionTolerance && Between(a, c, d))
                || (Math.Abs(cdB) <= IntersectionTolerance && Between(b, c, d));
        }

        private static bool Between(Vector2 p, Vector2 a, Vector2 b) =>
            p.X >= Math.Min(a.X, b.X) && p.X <= Math.Max(a.X, b.X)
            && p.Y >= Math.Min(a.Y, b.Y) && p.Y <= Math.Max(a.Y, b.Y);

        private static bool Contains(Vector2[] ring, Vector2 p)
        {
            bool inside = false;
            for (int i = 0; i < ring.Length; i++)
            {
                Vector2 a = ring[i];
                Vector2 b = ring[(i + 1) % ring.Length];
                if ((a.Y > p.Y) != (b.Y > p.Y)
                    && p.X < a.X + (((double)p.Y - a.Y) * ((double)b.X - a.X) / ((double)b.Y - a.Y)))
                {
                    inside = !inside;
                }
            }
            return inside;
        }

        private static double Cross(Vector2 a, Vector2 b, Vector2 c) =>
            (((double)b.X - a.X) * ((double)c.Y - a.Y)) - (((double)b.Y - a.Y) * ((double)c.X - a.X));

        private static double TwiceArea(Vector2[] ring)
        {
            double area = 0;
            for (int i = 0; i < ring.Length; i++) { area += Cross(ring[0], ring[i], ring[(i + 1) % ring.Length]); }
            return area;
        }

        internal static bool OnLine(Vector3 point, Vector3 origin, Vector3 direction, float length)
        {
            Vector3 delta = point - origin;
            float scale = Math.Max(length, Math.Max(Math.Abs(delta.X), Math.Max(Math.Abs(delta.Y), Math.Abs(delta.Z))));
            return float.IsFinite(scale) && Vector3.Cross(delta / scale, direction).Length() <= RelativeTolerance;
        }
    }
}
