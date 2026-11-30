// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Models.Mesh
{
    internal class StepBoundary(StepDocument document, StepMeshBuilder mesh, CancellationToken token)
    {
        private const int MaxFaceEdges = 256;
        private const byte ForwardUse = 1;
        private const byte ReverseUse = 2;
        private readonly Dictionary<int, int> _positions = [];
        private readonly Dictionary<int, (int Start, int End)> _edges = [];
        private readonly Dictionary<int, byte> _shellEdges = [];

        internal void Read(int[] items)
        {
            foreach (int id in items)
            {
                token.ThrowIfCancellationRequested();
                if (!document.Is(document.Get(id), "MANIFOLD_SOLID_BREP"u8))
                {
                    throw new NotSupportedException("STEP planar previews require manifold solid B-rep items.");
                }
                StepSyntax solid = document.Arguments(id, "MANIFOLD_SOLID_BREP"u8);
                solid.String();
                solid.Require((byte)',');
                StepSyntax shell = document.Arguments(solid.Reference(), "CLOSED_SHELL"u8);
                solid.Require((byte)')');
                shell.String();
                shell.Require((byte)',');
                List<int> faces = shell.References();
                shell.Require((byte)')');
                if (faces.Count == 0) { throw shell.Error("Closed shell has no faces."); }
                _shellEdges.Clear();
                foreach (int face in faces) { ReadFace(face); }
                if (_shellEdges.Values.Any(usage => usage != (ForwardUse | ReverseUse)))
                {
                    throw shell.Error("Closed shell has an unpaired edge.");
                }
            }
        }

        private void ReadFace(int id)
        {
            token.ThrowIfCancellationRequested();
            StepSyntax face = document.Arguments(id, "ADVANCED_FACE"u8);
            face.String();
            face.Require((byte)',');
            List<int> bounds = face.References();
            if (bounds.Count == 0) { throw face.Error("Advanced face has no bounds."); }
            face.Require((byte)',');
            int plane = face.Reference();
            if (!document.Is(document.Get(plane), "PLANE"u8))
            {
                throw new NotSupportedException("STEP B-rep preview supports planar faces only.");
            }
            face.Require((byte)',');
            bool sameSense = face.Logical();
            face.Require((byte)')');
            (Vector3 origin, Vector3 axis) = ReadPlane(plane);
            Vector3 normal = sameSense ? axis : -axis;
            List<int[]> loops = [];
            int edgeCount = 0;
            int outer = -1;
            foreach (int bound in bounds)
            {
                StepEntity entity = document.Get(bound);
                if (document.Is(entity, "FACE_OUTER_BOUND"u8))
                {
                    if (outer >= 0) { throw face.Error("Advanced face has more than one outer bound."); }
                    outer = loops.Count;
                }
                else if (!document.Is(entity, "FACE_BOUND"u8))
                {
                    throw face.Error("Unexpected face bound.");
                }
                int[] loop = ReadLoop(bound, entity, MaxFaceEdges - edgeCount);
                edgeCount += loop.Length;
                loops.Add(loop);
            }
            new StepPlanarRegion(mesh, origin, normal, token).Triangulate(loops, outer);
        }

        private int[] ReadLoop(int id, StepEntity entry, int maximumEdges)
        {
            if (maximumEdges < 3) { throw new NotSupportedException("STEP planar face exceeds the preview edge limit."); }
            StepSyntax bound = document.Parameters(entry);
            bound.Require((byte)'(');
            bound.String();
            bound.Require((byte)',');
            StepSyntax loop = document.Arguments(bound.Reference(), "EDGE_LOOP"u8);
            bound.Require((byte)',');
            bool forward = bound.Logical();
            bound.Require((byte)')');
            loop.String();
            loop.Require((byte)',');
            List<int> edgeIds = loop.References(maximumEdges);
            loop.Require((byte)')');
            if (edgeIds.Count < 3) { throw loop.Error($"STEP face bound #{id} requires at least three edges."); }

            int[] positions = new int[edgeIds.Count];
            int first = 0;
            int previous = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                (int start, int end) = ReadOrientedEdge(edgeIds[i], forward);
                if (i == 0) { first = start; }
                else if (previous != start) { throw loop.Error("STEP edge loop is disconnected."); }
                previous = end;
                positions[i] = ReadVertex(start);
            }
            if (previous != first) { throw loop.Error("STEP edge loop is open."); }
            if (!forward) { Array.Reverse(positions); }
            return positions;
        }

        private (int Start, int End) ReadOrientedEdge(int id, bool boundForward)
        {
            StepSyntax oriented = document.Arguments(id, "ORIENTED_EDGE"u8);
            oriented.String();
            oriented.Require((byte)',');
            oriented.Require((byte)'*');
            oriented.Require((byte)',');
            oriented.Require((byte)'*');
            oriented.Require((byte)',');
            int edge = oriented.Reference();
            oriented.Require((byte)',');
            bool forward = oriented.Logical();
            oriented.Require((byte)')');

            byte use = forward == boundForward ? ForwardUse : ReverseUse;
            byte previous = _shellEdges.GetValueOrDefault(edge);
            if ((previous & use) != 0) { throw oriented.Error("Closed shell repeats an oriented edge."); }
            _shellEdges[edge] = (byte)(previous | use);

            if (!_edges.TryGetValue(edge, out (int Start, int End) pair))
            {
                StepSyntax args = document.Arguments(edge, "EDGE_CURVE"u8);
                args.String();
                args.Require((byte)',');
                int start = args.Reference();
                args.Require((byte)',');
                int end = args.Reference();
                args.Require((byte)',');
                int geometry = args.Reference();
                args.Require((byte)',');
                bool sameSense = args.Logical();
                args.Require((byte)')');
                ValidateLine(geometry, start, end, sameSense);
                pair = (start, end);
                _edges.Add(edge, pair);
            }
            return forward ? pair : (pair.End, pair.Start);
        }

        private void ValidateLine(int id, int start, int end, bool sameSense)
        {
            StepEntity curve = document.Get(id);
            if (document.Is(curve, "SURFACE_CURVE"u8) || document.Is(curve, "INTERSECTION_CURVE"u8))
            {
                StepSyntax wrapper = document.Parameters(curve);
                wrapper.Require((byte)'(');
                wrapper.String();
                wrapper.Require((byte)',');
                id = wrapper.Reference();
                wrapper.Require((byte)',');
                foreach (int associated in wrapper.References()) { document.Get(associated); }
                wrapper.Require((byte)',');
                wrapper.Enumeration();
                wrapper.Require((byte)')');
                curve = document.Get(id);
            }
            if (!document.Is(curve, "LINE"u8))
            {
                throw new NotSupportedException("STEP planar B-rep preview supports straight edges only.");
            }
            StepSyntax line = document.Arguments(id, "LINE"u8);
            line.String();
            line.Require((byte)',');
            Vector3 origin = ReadPoint(line.Reference());
            line.Require((byte)',');
            StepSyntax vector = document.Arguments(line.Reference(), "VECTOR"u8);
            line.Require((byte)')');
            vector.String();
            vector.Require((byte)',');
            Vector3 direction = ReadDirection(vector.Reference());
            vector.Require((byte)',');
            if (vector.Real() <= 0) { throw vector.Error("Line vector magnitude must be positive."); }
            vector.Require((byte)')');

            Vector3 a = mesh.Position(ReadVertex(start));
            Vector3 b = mesh.Position(ReadVertex(end));
            Vector3 delta = b - a;
            float length = delta.Length();
            if (!float.IsFinite(length) || length <= 0
                || (Vector3.Dot(delta, direction) > 0) != sameSense
                || Vector3.Cross(delta / length, direction).Length() > StepPlanarRegion.RelativeTolerance
                || !StepPlanarRegion.OnLine(a, origin, direction, length)
                || !StepPlanarRegion.OnLine(b, origin, direction, length))
            {
                throw line.Error("Edge vertices disagree with the straight curve.");
            }
        }

        private (Vector3 Origin, Vector3 Normal) ReadPlane(int id)
        {
            StepSyntax plane = document.Arguments(id, "PLANE"u8);
            plane.String();
            plane.Require((byte)',');
            StepSyntax axis = document.Arguments(plane.Reference(), "AXIS2_PLACEMENT_3D"u8);
            plane.Require((byte)')');
            axis.String();
            axis.Require((byte)',');
            Vector3 origin = ReadPoint(axis.Reference());
            axis.Require((byte)',');
            Vector3 normal = axis.Take((byte)'$') ? Vector3.UnitZ : ReadDirection(axis.Reference());
            axis.Require((byte)',');
            if (!axis.Take((byte)'$')) { ReadDirection(axis.Reference()); }
            axis.Require((byte)')');
            return (origin, normal);
        }

        private int ReadVertex(int id)
        {
            if (_positions.TryGetValue(id, out int index)) { return index; }
            StepSyntax args = document.Arguments(id, "VERTEX_POINT"u8);
            args.String();
            args.Require((byte)',');
            Vector3 coordinates = ReadPoint(args.Reference());
            args.Require((byte)')');
            index = mesh.AddPosition(coordinates);
            _positions.Add(id, index);
            return index;
        }

        private Vector3 ReadPoint(int id)
        {
            StepSyntax args = document.Arguments(id, "CARTESIAN_POINT"u8);
            args.String();
            args.Require((byte)',');
            (double x, double y, double z) = args.Triple();
            args.Require((byte)')');
            return mesh.ScalePoint(x, y, z);
        }

        private Vector3 ReadDirection(int id)
        {
            StepSyntax args = document.Arguments(id, "DIRECTION"u8);
            args.String();
            args.Require((byte)',');
            (double x, double y, double z) = args.Triple();
            args.Require((byte)')');
            double magnitude = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
            if (magnitude <= 0) { throw args.Error("Direction ratios must not all be zero."); }
            return Vector3.Normalize(new((float)(x / magnitude), (float)(y / magnitude), (float)(z / magnitude)));
        }
    }
}
