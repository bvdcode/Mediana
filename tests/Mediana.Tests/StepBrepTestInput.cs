// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Text;

namespace Mediana.Tests
{
    internal static class StepBrepTestInput
    {
        internal static byte[] BoxWithSquareThroughHole()
        {
            const string Header = """
                ISO-10303-21;
                HEADER;
                FILE_DESCRIPTION(('Box with a square through hole'),'2;1');
                FILE_NAME('box.step','',(''),(''),'','','');
                FILE_SCHEMA(('AUTOMOTIVE_DESIGN'));
                ENDSEC;
                DATA;
                """;
            StringBuilder output = new StringBuilder(Header).AppendLine();
            int id = 0;
            int Add(string entity)
            {
                output.AppendLine(FormattableString.Invariant($"#{++id}={entity};"));
                return id;
            }

            Vector3[] points =
            [
                new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0),
                new(1, 1, 0), new(3, 1, 0), new(3, 3, 0), new(1, 3, 0),
                new(0, 0, 1), new(4, 0, 1), new(4, 4, 1), new(0, 4, 1),
                new(1, 1, 1), new(3, 1, 1), new(3, 3, 1), new(1, 3, 1)
            ];
            int[] coordinates = Array.ConvertAll(points, point => Add($"CARTESIAN_POINT('',{Tuple(point)})"));
            int[] vertices = Array.ConvertAll(coordinates, point => Add($"VERTEX_POINT('',#{point})"));
            Dictionary<(int Start, int End), int> edges = [];
            List<int> faces =
            [
                Face([8, 9, 10, 11], [12, 15, 14, 13]),
                Face([3, 2, 1, 0], [4, 5, 6, 7])
            ];
            for (int a = 0; a < 4; a++)
            {
                int b = (a + 1) % 4;
                faces.Add(Face([a, b, b + 8, a + 8]));
                faces.Add(Face([b + 4, a + 4, a + 12, b + 12]));
            }
            int millimetres = Add("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))");
            int context = Add($"(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNIT_ASSIGNED_CONTEXT((#{millimetres}))REPRESENTATION_CONTEXT('',''))");
            int shell = Add($"CLOSED_SHELL('',({References(faces)}))");
            int solid = Add($"MANIFOLD_SOLID_BREP('',#{shell})");
            Add($"ADVANCED_BREP_SHAPE_REPRESENTATION('',(#{solid}),#{context})");
            return Encoding.UTF8.GetBytes(output.AppendLine("ENDSEC;").AppendLine("END-ISO-10303-21;").ToString());

            int Face(int[] outer, int[]? hole = null)
            {
                int anchor = outer[0];
                Vector3 normal = Vector3.Cross(points[outer[1]] - points[anchor], points[outer[2]] - points[anchor]);
                int direction = Add($"DIRECTION('',{Tuple(normal)})");
                int axis = Add($"AXIS2_PLACEMENT_3D('',#{coordinates[anchor]},#{direction},$)");
                int plane = Add($"PLANE('',#{axis})");
                string bounds = $"#{Bound(outer, "FACE_OUTER_BOUND")}";
                if (hole is not null) { bounds += $",#{Bound(hole, "FACE_BOUND")}"; }
                return Add($"ADVANCED_FACE('',({bounds}),#{plane},.T.)");
            }

            int Bound(int[] ring, string kind)
            {
                List<int> ordered = [];
                for (int i = 0; i < ring.Length; i++)
                {
                    int a = ring[i], b = ring[(i + 1) % ring.Length];
                    bool forward = a < b;
                    (int start, int end) = forward ? (a, b) : (b, a);
                    if (!edges.TryGetValue((start, end), out int edge))
                    {
                        int direction = Add($"DIRECTION('',{Tuple(points[end] - points[start])})");
                        int vector = Add($"VECTOR('',#{direction},1.)");
                        int line = Add($"LINE('',#{coordinates[start]},#{vector})");
                        edge = Add($"EDGE_CURVE('',#{vertices[start]},#{vertices[end]},#{line},.T.)");
                        edges.Add((start, end), edge);
                    }
                    string orientation = forward ? ".T." : ".F.";
                    ordered.Add(Add($"ORIENTED_EDGE('',*,*,#{edge},{orientation})"));
                }
                int loop = Add($"EDGE_LOOP('',({References(ordered)}))");
                return Add($"{kind}('',#{loop},.T.)");
            }
        }

        private static string Tuple(Vector3 value) => FormattableString.Invariant($"({value.X:0.0},{value.Y:0.0},{value.Z:0.0})");
        private static string References(IEnumerable<int> values) => string.Join(',', values.Select(value => $"#{value}"));
    }
}
