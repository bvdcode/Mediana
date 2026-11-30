// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Models.Mesh
{
    internal class StepPlanarSweep(StepMeshBuilder mesh, Vector3 normal, CancellationToken token)
    {
        private readonly List<StepSweepEdge> _edges = [];
        private readonly Dictionary<(int Edge, float Height), int> _vertices = [];

        internal void Triangulate(List<int[]> loops, List<Vector2[]> rings)
        {
            SortedSet<float> heights = [];
            for (int i = 0; i < loops.Count; i++)
            {
                int[] loop = loops[i];
                Vector2[] ring = rings[i];
                for (int j = 0; j < ring.Length; j++)
                {
                    int next = (j + 1) % ring.Length;
                    Vector2 a = ring[j], b = ring[next];
                    heights.Add(a.Y);
                    if (a.Y < b.Y) { _edges.Add(new(a, b, loop[j], loop[next])); }
                    if (a.Y > b.Y) { _edges.Add(new(b, a, loop[next], loop[j])); }
                }
            }

            List<(double X, int Edge)> active = [];
            float bottom = heights.Min;
            foreach (float top in heights)
            {
                if (bottom != top)
                {
                    token.ThrowIfCancellationRequested();
                    active.Clear();
                    double middle = ((double)bottom + top) * 0.5;
                    for (int i = 0; i < _edges.Count; i++)
                    {
                        StepSweepEdge edge = _edges[i];
                        if (edge.Low.Y < middle && middle < edge.High.Y) { active.Add((edge.X(middle), i)); }
                    }
                    if (active.Count % 2 != 0) { throw new InvalidDataException("STEP planar bounds do not enclose a region."); }
                    active.Sort();
                    for (int i = 0; i < active.Count; i += 2)
                    {
                        AddTrapezoid(active[i].Edge, active[i + 1].Edge, bottom, top);
                    }
                }
                bottom = top;
            }
        }

        private void AddTrapezoid(int left, int right, float bottom, float top)
        {
            int a = Vertex(left, bottom);
            int b = Vertex(right, bottom);
            int c = Vertex(right, top);
            int d = Vertex(left, top);
            if (_edges[left].X(bottom) < _edges[right].X(bottom)) { mesh.AddTriangle(a, b, c, normal, normal, normal); }
            if (_edges[left].X(top) < _edges[right].X(top)) { mesh.AddTriangle(a, c, d, normal, normal, normal); }
        }

        private int Vertex(int id, float height)
        {
            StepSweepEdge edge = _edges[id];
            if (height == edge.Low.Y) { return edge.LowIndex; }
            if (height == edge.High.Y) { return edge.HighIndex; }
            if (_vertices.TryGetValue((id, height), out int index)) { return index; }
            Vector3 a = mesh.Position(edge.LowIndex);
            Vector3 b = mesh.Position(edge.HighIndex);
            double blend = edge.Fraction(height);
            Vector3 point = new(
                (float)(a.X + (blend * ((double)b.X - a.X))),
                (float)(a.Y + (blend * ((double)b.Y - a.Y))),
                (float)(a.Z + (blend * ((double)b.Z - a.Z))));
            index = mesh.AddPosition(point);
            _vertices.Add((id, height), index);
            return index;
        }
    }
}
