// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;
using System.Xml;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Drawing;
using Mediana.Images.Svg;

namespace Mediana.Tests
{
    public class SvgImageDecoderTests
    {
        [Theory]
        [InlineData("utf-8")]
        [InlineData("utf-16")]
        [InlineData("utf-16BE")]
        [InlineData("utf-32")]
        [InlineData("utf-32BE")]
        [InlineData("iso-8859-1")]
        public async Task ByteEncodingAndDeclaredNonAsciiTextArePreserved(string name)
        {
            Encoding encoding = name switch
            {
                "utf-8" => new UTF8Encoding(true, true),
                "utf-16" => new UnicodeEncoding(false, true, true),
                "utf-16BE" => new UnicodeEncoding(true, true, true),
                "utf-32" => new UTF32Encoding(false, true, true),
                "utf-32BE" => new UTF32Encoding(true, true, true),
                "iso-8859-1" => Encoding.Latin1,
                _ => throw new ArgumentOutOfRangeException(nameof(name))
            };
            string xml = $"<?xml version='1.0' encoding='{name}'?><svg width='20' height='20'><text x='0' y='15'>é</text></svg>";
            byte[] input = [.. encoding.GetPreamble(), .. encoding.GetBytes(xml)];
            DrawingRenderOptions options = new() { Supersampling = 1 };
            PixelBuffer expected = SvgRenderer.Render(SvgReader.Read(xml), options);
            Assert.True(expected.Pixels.Span.ContainsAnyExcept((byte)0));
            SvgImageDecoder decoder = new(renderOptions: options);
            Assert.True(decoder.CanDecode(input));
            MediaBufferAllocator allocator = new(32 * 1024);
            await using ShortReadSource source = new(input);
            using (VideoFrame frame = await new MediaEngineBuilder().AddImageDecoder(decoder).Build().DecodeImageAsync(source, allocator))
            {
                Assert.Equal(expected.Pixels.ToArray(), frame.Data.ToArray());
                Assert.Equal(SampleAspectRatio.Square, frame.Format.SampleAspectRatio);
                Assert.Equal(VideoColorInfo.Srgb, frame.Format.Color);
                Assert.False(source.IsDisposed);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            using ReadOnlyMemoryStream stream = new(input);
            SvgDocument fromStream = await SvgReader.ReadAsync(stream);
            Assert.Equal(expected.Pixels.ToArray(), SvgRenderer.Render(fromStream, options).Pixels.ToArray());
            Assert.True(stream.CanRead);
        }

        [Fact]
        public async Task StaticPreviewKeepsTheAuthoredStateWithScriptsAndCssTransitions()
        {
            ReadOnlyMemory<byte> input = """
                <svg xmlns="http://www.w3.org/2000/svg" width="2" height="1" data-state="1"
                     onload="this.setAttribute('data-state', '2')">
                    <script>document.documentElement.setAttribute('data-state', '2')</script>
                    <style>
                        rect { -webkit-transition: opacity 1s; -moz-transition: opacity 1s; transition: opacity 1s }
                        [data-state="1"] > #alternate, [data-state="2"] > #initial { opacity: 0 }
                    </style>
                    <rect id="initial" width="2" height="1" fill="red" style="transition-duration: 1s"/>
                    <rect id="alternate" width="2" height="1" fill="blue"/>
                </svg>
                """u8.ToArray();
            DrawingRenderOptions options = new() { Supersampling = 1 };
            MediaBufferAllocator allocator = new(4096);
            await Assert.ThrowsAsync<NotSupportedException>(async () =>
                await new SvgImageDecoder(renderOptions: options).DecodeAsync(input, new(), allocator));

            SvgImageDecoder preview = new(new() { StaticPreview = true }, options);
            using VideoFrame frame = await preview.DecodeAsync(input, new(), allocator);
            Assert.Equal((2, 1), (frame.Format.Width, frame.Format.Height));
            Assert.Equal(new byte[] { 255, 0, 0, 255, 255, 0, 0, 255 }, frame.Data.ToArray());

            ReadOnlyMemory<byte> unsupported = """
                <svg width="2" height="1"><rect width="2" height="1" style="transition-extra: 1s"/></svg>
                """u8.ToArray();
            await Assert.ThrowsAsync<NotSupportedException>(async () => await preview.DecodeAsync(unsupported, new(), allocator));
        }

        [Fact]
        public async Task AttributeAndChildSelectorsMatchDirectParentsAndUseCssSpecificity()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data/Svg/css-attribute-child.svg"));
            SvgImageDecoder decoder = new(renderOptions: new() { Supersampling = 1 });
            List<string> warnings = [];
            using VideoFrame frame = await decoder.DecodeAsync(input, new() { WarningHandler = warnings.Add }, new(128 * 1024));
            Assert.Empty(warnings);
            Assert.Equal((80, 20), (frame.Format.Width, frame.Format.Height));
            for (int y = 0; y < 20; y++)
            {
                for (int x = 0; x < 80; x++)
                {
                    ReadOnlySpan<byte> expected = x switch
                    {
                        < 20 => [0, 255, 0, 255],
                        < 40 => [0, 0, 255, 255],
                        < 60 => [255, 255, 0, 255],
                        _ => [0, 0, 255, 255]
                    };
                    Assert.True(frame.Data.Span.Slice((y * 80 + x) * 4, 4).SequenceEqual(expected));
                }
            }
        }

        [Fact]
        public async Task RenderingFailureReleasesTheReservedOutputAndInsufficientBudgetStopsBeforeEffects()
        {
            byte[] input = "<svg width='4' height='4'><g opacity='.5'><rect width='4' height='4'/></g></svg>"u8.ToArray();
            SvgImageDecoder decoder = new(renderOptions: new() { Supersampling = 1, MaximumEffectBytes = 1 });
            MediaBufferAllocator allocator = new(64);
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await decoder.DecodeAsync(input, new(), allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
            MediaBufferAllocator insufficient = new(63);
            await Assert.ThrowsAsync<MediaMemoryLimitException>(async () => await decoder.DecodeAsync(input, new(), insufficient));
            Assert.Equal(0, insufficient.AllocatedBytes);
        }

        [Fact]
        public async Task LimitsUnknownRootAndExternalEntitiesRemainExplicit()
        {
            byte[] input = "<svg width='4' height='4'/>"u8.ToArray();
            MediaBufferAllocator allocator = new(1024);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await new SvgImageDecoder(new() { MaximumInputBytes = 1 }).DecodeAsync(input, new(), allocator));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await new SvgImageDecoder(renderOptions: new() { MaximumSamples = 1 }).DecodeAsync(input, new(), allocator));
            await Assert.ThrowsAsync<InvalidDataException>(async () => await new SvgImageDecoder().DecodeAsync("<html/>"u8.ToArray(), new(), allocator));
            byte[] external = "<!DOCTYPE svg [<!ENTITY external SYSTEM 'file:///unavailable'>]><svg width='1' height='1'><text>&external;</text></svg>"u8.ToArray();
            await Assert.ThrowsAsync<XmlException>(async () => await new SvgImageDecoder().DecodeAsync(external, new(), allocator));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await new SvgImageDecoder().DecodeAsync(input, new(), allocator, new CancellationToken(true)));
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
