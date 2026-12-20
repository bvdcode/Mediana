// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Runtime.InteropServices;

namespace Mediana.CatalogGenerator.Tests
{
    public class CatalogGenerationTests
    {
        private static readonly MetadataReference Runtime = MetadataReference.CreateFromFile(
            Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Private.CoreLib.dll"));

        [Fact]
        public void RegistersNewImplementationsAndIgnoresUnrelatedProperties()
        {
            GeneratorRunResult result = Generate("""
                public class NewReader(int limit = 1) : IContainerReaderFactory { }
                public class WrappedReader : IContainerReaderFactory { }
                public class Decorator : IContainerReaderFactory { }
                """, """
                private NewReader First => new();
                private NewReader Second => new();
                [CatalogProvider] private Decorator Custom => new();
                """, "[CatalogExclude<WrappedReader>]");
            Assert.Empty(result.Diagnostics);
            string code = Assert.Single(result.GeneratedSources).SourceText.ToString();
            Assert.Contains("new global::Mediana.Containers.NewReader()", code);
            Assert.Contains("AddContainer(Custom)", code);
            Assert.DoesNotContain("WrappedReader", code);
        }

        [Fact]
        public void NewAudioAndVideoFactoriesJoinTheirDecoderGroupsWithoutProviders()
        {
            GeneratorRunResult result = Generate("", "", decoders: """
                public class NewAudio : IAudioDecoderFactory { }
                public class NewVideo : IVideoDecoderFactory { }
                """);
            Assert.Empty(result.Diagnostics);
            string code = Assert.Single(result.GeneratedSources).SourceText.ToString();
            Assert.Contains("builder.AddAudioDecoder(new global::Mediana.Codecs.NewAudio())", code);
            Assert.Contains("builder.AddVideoDecoder(new global::Mediana.Codecs.NewVideo())", code);
        }

        [Fact]
        public void DuplicateProvidersPointToTheSecondDeclaration()
        {
            GeneratorRunResult result = Generate("public class Reader : IContainerReaderFactory { }", """
                [CatalogProvider] private Reader One => new();
                [CatalogProvider] private Reader[] Two => [];
                """);
            Diagnostic diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal("MED001", diagnostic.Id);
            Assert.Equal("Two", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        }

        [Fact]
        public void RequiredConstructorArgumentRequiresAProvider()
        {
            GeneratorRunResult result = Generate("public class Reader(int limit) : IContainerReaderFactory { }", "");
            Assert.Equal("MED002", Assert.Single(result.Diagnostics).Id);
            Assert.DoesNotContain("new global::Mediana.Containers.Reader()", Assert.Single(result.GeneratedSources).SourceText.ToString());
        }

        [Theory]
        [InlineData("int Count => 1;")]
        [InlineData("string Name => string.Empty;")]
        public void InvalidProviderShapeIsReported(string declaration)
        {
            GeneratorRunResult result = Generate("", "[CatalogProvider] private " + declaration);
            Assert.Equal("MED003", Assert.Single(result.Diagnostics).Id);
        }

        private static GeneratorRunResult Generate(string readers, string members, string attributes = "", string decoders = "")
        {
            CSharpCompilation module = CSharpCompilation.Create("Mediana.Containers.Sample",
                [CSharpSyntaxTree.ParseText($$"""
                    namespace Mediana.Containers
                    {
                        public interface IContainerReaderFactory { }
                        {{readers}}
                    }
                    namespace Mediana.Codecs
                    {
                        public interface IAudioDecoderFactory { }
                        public interface IVideoDecoderFactory { }
                        {{decoders}}
                    }
                    """)], [Runtime], new(OutputKind.DynamicallyLinkedLibrary));
            using MemoryStream image = new();
            Assert.True(module.Emit(image).Success);
            CSharpCompilation library = CSharpCompilation.Create("Mediana.Auto",
                [CSharpSyntaxTree.ParseText($$"""
                    using Mediana.Containers;
                    namespace Mediana
                    {
                        internal class CatalogProviderAttribute : System.Attribute { }
                        internal class CatalogExcludeAttribute<T> : System.Attribute { }
                        internal class MediaEngineBuilder
                        {
                            public void AddContainer(IContainerReaderFactory factory) { }
                            public void AddAudioDecoder(Codecs.IAudioDecoderFactory factory) { }
                            public void AddVideoDecoder(Codecs.IVideoDecoderFactory factory) { }
                        }
                        {{attributes}}
                        internal partial class MediaCatalog
                        {
                            {{members}}
                        }
                    }
                    """)], [Runtime, MetadataReference.CreateFromImage(image.ToArray())], new(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new MediaCatalogGenerator());
            driver = driver.RunGeneratorsAndUpdateCompilation(library, out Compilation output, out _);
            GeneratorRunResult result = Assert.Single(driver.GetRunResult().Results);
            Assert.Null(result.Exception);
            Assert.DoesNotContain(output.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            return result;
        }
    }
}
