// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Models.Mesh;
using System.Numerics;
using System.Text;

namespace Mediana.Tests
{
    public class StepReaderTests
    {
        internal const string TessellatedPart = """
            ISO-10303-21;
            HEADER;
            FILE_DESCRIPTION(('Part with a quoted ''label;'''),'2;1');
            FILE_NAME('part.step','',(''),(''),'','','');
            FILE_SCHEMA(('AP242_MANAGED_MODEL_BASED_3D_ENGINEERING_MIM_LF'));
            ENDSEC;
            DATA;
            /* A forward reference, with three-dimensional coordinates in metres. */
            #1=TESSELLATED_SHAPE_REPRESENTATION('',(#2),#5);
            #2=TESSELLATED_SOLID('',(#3),$);
            #3=COMPLEX_TRIANGULATED_FACE('',#4,5,((0.,0.,1.)),$,(1,2,3,4,1),((5,2,3,4)),());
            #4=COORDINATES_LIST('',4,((0.,0.,0.),(1.E-2,0.,0.),(0.,1.E-2,0.),(1.E-2,1.E-2,0.)));
            #5=(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNIT_ASSIGNED_CONTEXT((#6))REPRESENTATION_CONTEXT('',''));
            #6=(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT($,.METRE.));
            #7=COORDINATES_LIST('unreferenced',1,((100.,100.,100.)));
            ENDSEC;
            END-ISO-10303-21;
            """;

        [Fact]
        public void ReadsIndexedStripsWithSharedNormalsAndUnits()
        {
            TriangleMesh mesh = StepReader.Read(Encoding.UTF8.GetBytes(TessellatedPart));
            Assert.Equal(4, mesh.Vertices.Length);
            Assert.Equal(new Vector3(10, 10, 0), mesh.Vertices.Span[3]);
            Assert.Equal(new[] { 0, 1, 2, 2, 1, 3 }, mesh.TriangleIndices.ToArray());
            Assert.All(mesh.CornerNormals.ToArray(), normal => Assert.Equal(Vector3.UnitZ, normal));
        }

        [Fact]
        public void ReadsTriangleListsAndFans()
        {
            string triangles = TessellatedPart.Replace(
                "COMPLEX_TRIANGULATED_FACE('',#4,5,((0.,0.,1.)),$,(1,2,3,4,1),((5,2,3,4)),())",
                "TRIANGULATED_FACE('',#4,4,(),$,(),((1,2,3),(3,2,4)))", StringComparison.Ordinal);
            string fans = TessellatedPart.Replace(
                "(1,2,3,4,1),((5,2,3,4)),()", "(1,2,3,4,1),(),((5,2,4,3))", StringComparison.Ordinal);
            Assert.Equal(new[] { 0, 1, 2, 2, 1, 3 }, StepReader.Read(Encoding.UTF8.GetBytes(triangles)).TriangleIndices.ToArray());
            Assert.Equal(new[] { 0, 1, 3, 0, 3, 2 }, StepReader.Read(Encoding.UTF8.GetBytes(fans)).TriangleIndices.ToArray());
        }

        [Fact]
        public void ResolvesConversionBasedLengthUnits()
        {
            string part = TessellatedPart.Replace("#6=(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT($,.METRE.));",
                """
                #6=(CONVERSION_BASED_UNIT('INCH',#8)LENGTH_UNIT()NAMED_UNIT(#10));
                #8=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(25.4),#9);
                #9=(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.));
                #10=DIMENSIONAL_EXPONENTS(1.,0.,0.,0.,0.,0.,0.);
                """, StringComparison.Ordinal);
            TriangleMesh mesh = StepReader.Read(Encoding.UTF8.GetBytes(part));
            Assert.Equal(new Vector3(0.254f, 0.254f, 0), mesh.Vertices.Span[3]);
        }

        [Theory]
        [InlineData("END-ISO-10303-21;", "")]
        [InlineData("5,2,3,4", "5,2,6,4")]
        [InlineData("#7=COORDINATES_LIST", "#4=COORDINATES_LIST")]
        [InlineData("'',#4,5", "'',#99,5")]
        public void RejectsMalformedPart(string before, string after)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(TessellatedPart.Replace(before, after, StringComparison.Ordinal));
            Assert.Throws<InvalidDataException>(() => StepReader.Read(bytes));
        }

        [Fact]
        public async Task RoutesThroughTheMeshDecoderAndOwnsTheRenderedFrame()
        {
            byte[] encoded = Encoding.UTF8.GetBytes(TessellatedPart);
            Assert.Equal(2, (await MeshReader.ReadAsync(encoded)).TriangleCount);
            MeshImageDecoder decoder = new(new() { Width = 64, Height = 64, ShadowMapSize = 64 });
            MediaEngine engine = new MediaEngineBuilder().AddImageDecoder(decoder).Build();
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            using (VideoFrame frame = await engine.DecodeImageAsync(encoded, allocator))
            {
                Assert.Equal(64, frame.Format.Width);
                Assert.True(allocator.AllocatedBytes > 0);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Equal("step", (await decoder.ReadInfoAsync(encoded)).FormatId);
        }

        [Fact]
        public void EnforcesBudgetsAndCancellation()
        {
            byte[] bytes = Encoding.UTF8.GetBytes(TessellatedPart);
            Assert.Throws<InvalidDataException>(() => StepReader.Read(bytes, new() { MaxInputBytes = 16 }));
            Assert.Throws<InvalidDataException>(() => StepReader.Read(bytes, new() { MaxEntityCount = 2 }));
            Assert.Throws<InvalidDataException>(() => StepReader.Read(bytes, new() { MaxVertexCount = 3 }));
            Assert.Throws<InvalidDataException>(() => StepReader.Read(bytes, new() { MaxTriangleCount = 1 }));
            Assert.Throws<OperationCanceledException>(() => StepReader.Read(bytes, cancellationToken: new(true)));
        }
    }
}
