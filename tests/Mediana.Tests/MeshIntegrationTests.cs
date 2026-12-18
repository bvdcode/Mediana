// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Documents.OpenXml;
using Mediana.Documents.Word;
using Mediana.Models.Mesh;
using System.IO.Compression;
using System.Text;

namespace Mediana.Tests
{
    public class MeshIntegrationTests
    {
        [Fact]
        public async Task BinaryStlRecognitionUsesCompleteLengthForLargeSequentialInputs()
        {
            byte[] data = MeshGeometryTestInput.BinaryTriangles(128);
            MeshImageDecoder decoder = new(new() { Width = 32, Height = 32, ShadowMapSize = 64 });
            Assert.False(decoder.CanDecode(data.AsSpan(0, decoder.ProbeLength)));
            Assert.True(decoder.CanDecode(data.AsSpan(0, decoder.ProbeLength), data.Length));
            Assert.False(decoder.CanDecode(data.AsSpan(0, decoder.ProbeLength), data.Length + 1));
            MediaEngine engine = new MediaEngineBuilder().AddImageDecoder(decoder).Build();
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using ShortReadSource source = new(data);
            using (Mediana.Core.Video.VideoFrame frame = await engine.DecodeImageAsync(source, allocator)) { Assert.Equal(32, frame.Format.Width); }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public Task BoundedMeshPreviewsAndFramePublication() => MeshTestInput.VerifyAsync();

        [Fact]
        public async Task MixedRootsAndMismatchedContentTypesCannotSelectAnotherDecoder()
        {
            OpenXmlImageDecoder decoder = new([new WordPageDecoder(), new ThreeMfPageDecoder()]);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await decoder.DecodeAsync(MeshTestInput.Package(mixedRoots: true), new(), allocator));
            await Assert.ThrowsAsync<NotSupportedException>(async () => await decoder.DecodeAsync(MeshTestInput.Package(contentType: WordReader.DocumentContentType), new(), allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ThreeMfDistinguishesIncompleteZipFromUnsupportedGeometry()
        {
            const int EmptyCommentEndRecordLength = 22;
            byte[] supported = MeshTestInput.Package();
            Assert.True(supported.AsSpan(supported.Length - EmptyCommentEndRecordLength).StartsWith("PK\x05\x06"u8));
            ReadOnlyMemory<byte> incomplete = supported.AsMemory(0, supported.Length - EmptyCommentEndRecordLength);
            byte[] beamLattice = MeshTestInput.Package(MeshTestInput.Model.Replace("<model ",
                "<model xmlns:b=\"http://schemas.microsoft.com/3dmanufacturing/beamlattice/2017/02\" requiredextensions=\"b\" ",
                StringComparison.Ordinal));

            ThreeMfPageDecoder page = new(renderOptions: new() { Width = 32, Height = 32, ShadowMapSize = 64 });
            MediaEngine engine = new MediaEngineBuilder().AddImageDecoder(new OpenXmlImageDecoder([page])).Build();
            MediaBufferAllocator allocator = new(1024 * 1024);
            using (Mediana.Core.Video.VideoFrame frame = await engine.DecodeImageAsync(supported, allocator))
            {
                Assert.Equal(32, frame.Format.Width);
            }

            await Assert.ThrowsAsync<InvalidDataException>(async () => await engine.DecodeImageAsync(incomplete, allocator));
            NotSupportedException exception = await Assert.ThrowsAsync<NotSupportedException>(async () => await engine.DecodeImageAsync(beamLattice, allocator));
            Assert.Equal("3MF requires unsupported extension 'b'.", exception.Message);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ThreeMfPreviewReadsOnlyTheRootWithinTheXmlElementBudget()
        {
            byte[] data = MeshTestInput.Package();
            OpenXmlImageDecoder decoder = new([new ThreeMfPageDecoder()], new() { MaximumXmlElements = 6 });
            Assert.True((await decoder.ReadInfoAsync(data)).IsPreviewCanvas);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await decoder.DecodeAsync(data, new(), new(1024 * 1024)));
        }

        [Theory]
        [InlineData(1023, 2048)]
        [InlineData(2048, 1023)]
        public async Task ThreeMfPreviewAndDecodeEnforceBothPartLimits(int modelLimit, int packageLimit)
        {
            byte[] data = MeshTestInput.Package(MeshTestInput.Model.PadRight(1024));
            ThreeMfPageDecoder page = new(new() { MaxPartBytes = modelLimit });
            OpenXmlImageDecoder decoder = new([page], new() { MaximumPartBytes = packageLimit });
            MediaBufferAllocator allocator = new(1024 * 1024);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await decoder.ReadInfoAsync(data));
            await Assert.ThrowsAsync<InvalidDataException>(async () => await decoder.DecodeAsync(data, new(), allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ThreeMfPreviewAndDecodeAcceptExactBudgetsWithoutReadingRootRelationshipsTwice()
        {
            const int ModelBytes = 1024;
            byte[] data = MeshTestInput.Package(MeshTestInput.Model.PadRight(ModelBytes));
            using ZipArchive archive = new(new MemoryStream(data), ZipArchiveMode.Read);
            ThreeMfPageDecoder page = new(new() { MaxPartBytes = ModelBytes }, new() { Width = 32, Height = 32, ShadowMapSize = 64 });
            OpenXmlImageDecoder decoder = new([page], new()
            {
                MaximumPartBytes = ModelBytes,
                MaximumUncompressedBytes = archive.Entries.Sum(entry => entry.Length)
            });
            Assert.Equal(32, (await decoder.ReadInfoAsync(data)).Width);
            MediaBufferAllocator allocator = new(1024 * 1024);
            using (VideoFrame frame = await decoder.DecodeAsync(data, new(), allocator)) { Assert.Equal(32, frame.Format.Width); }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task ThreeMfPreviewAndDecodeRejectInvalidReaderOptions()
        {
            byte[] data = MeshTestInput.Package();
            OpenXmlImageDecoder decoder = new([new ThreeMfPageDecoder(new() { MaxPartBytes = 0 })]);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>("MaxPartBytes", async () => await decoder.ReadInfoAsync(data));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>("MaxPartBytes", async () => await decoder.DecodeAsync(data, new(), new(1024 * 1024)));
        }

        [Fact]
        public async Task ModelLimitsRejectBeforePreviewAndPackageReadersPreserveTheirOwner()
        {
            byte[] data = MeshTestInput.Package();
            using OpenXmlPackage package = OpenXmlPackage.Open(data);
            ThreeMfDocument document = await ThreeMfReader.ReadAsync(package);
            Assert.Single(document.BuildItems);
            Assert.Equal("3D/main.model", package.CanonicalPart("3d/MAIN.model"));
            await Assert.ThrowsAsync<InvalidDataException>(() => ThreeMfReader.ReadAsync(data, new() { MaxXmlDepth = 2 }));
            await Assert.ThrowsAsync<InvalidDataException>(() => ThreeMfReader.ReadAsync(data, new() { MaxXmlElements = 4 }));
        }

        [Fact]
        public async Task CompleteMemoryInputDoesNotDependOnFilenameHints()
        {
            Assert.Equal(1, (await MeshReader.ReadAsync(MeshGeometryTestInput.BinaryTriangle())).TriangleCount);
            Assert.Equal(1, (await MeshReader.ReadAsync(Encoding.UTF8.GetBytes(MeshTestInput.AsciiTriangle))).TriangleCount);
            Assert.Equal(1, (await MeshReader.ReadAsync(Encoding.UTF8.GetBytes(MeshTestInput.ObjTriangle))).TriangleCount);
            await Assert.ThrowsAsync<NotSupportedException>(() => MeshReader.ReadAsync("unrecognized content"u8.ToArray()));
        }
    }
}
