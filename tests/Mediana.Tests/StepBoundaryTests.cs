// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;
using Mediana.Models.Mesh;
using System.Numerics;
using System.Text;

namespace Mediana.Tests
{
    public class StepBoundaryTests
    {
        [Fact]
        public void RendersPlanarBrepAndPreservesItsThroughHole()
        {
            TriangleMesh mesh = StepReader.Read(StepBrepTestInput.BoxWithSquareThroughHole());
            ReadOnlySpan<Vector3> positions = mesh.Vertices.Span;
            ReadOnlySpan<int> indices = mesh.TriangleIndices.Span;
            double volume = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = positions[indices[i]], b = positions[indices[i + 1]], c = positions[indices[i + 2]];
                Vector3 cross = Vector3.Cross(b - a, c - a);
                Assert.True(Vector3.Dot(cross, mesh.CornerNormals.Span[i]) > 0);
                volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6d;
            }
            Assert.Equal(12, volume, precision: 5);

            using PixelBuffer pixels = MeshRenderer.Render(mesh, new()
            {
                CameraDirection = Vector3.UnitZ,
                CameraUp = Vector3.UnitY,
                Width = 64,
                Height = 64,
                Supersampling = 1,
                Shadows = false,
                AmbientOcclusion = false
            });
            Assert.Equal(0, pixels[32, 32].A);
            Assert.Equal(255, pixels[12, 32].A);
        }

        [Fact]
        public void DeclinesCurvedBrepInsteadOfRenderingOnlyThePlanarFaces()
        {
            string valid = Encoding.UTF8.GetString(StepBrepTestInput.BoxWithSquareThroughHole());
            byte[] encoded = Encoding.UTF8.GetBytes(valid.Replace("PLANE(", "CYLINDRICAL_SURFACE(", StringComparison.Ordinal));
            Assert.Throws<NotSupportedException>(() => StepReader.Read(encoded));
        }

        [Fact]
        public void RejectsAClosedShellWithAMissingFace()
        {
            string valid = Encoding.UTF8.GetString(StepBrepTestInput.BoxWithSquareThroughHole());
            int faces = valid.IndexOf("=CLOSED_SHELL('',(#", StringComparison.Ordinal) + "=CLOSED_SHELL('',(".Length;
            int separator = valid.IndexOf(',', faces);
            byte[] encoded = Encoding.UTF8.GetBytes(valid.Remove(faces, separator + 1 - faces));
            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => StepReader.Read(encoded));
            Assert.Contains("unpaired edge", exception.Message, StringComparison.Ordinal);
        }
    }
}
