// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Png;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Documents.Word;
using Mediana.Drawing;
using Mediana.Tests;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class WordPictureCropTests
    {
        [Theory]
        [InlineData("50000", false)]
        [InlineData("50%", false)]
        [InlineData("32768f", true)]
        [InlineData("0.5", true)]
        public async Task CropStretchesOnlyTheSelectedSourceToTheInlineBox(string left, bool vml)
        {
            Rgba32 blue = new(0, 0, 255);
            using PixelBuffer source = new(4, 2);
            source.Clear(blue);
            for (int y = 0; y < source.Height; y++)
            {
                source[0, y] = source[1, y] = new(255, 0, 0);
            }
            using VideoFrame frame = source.PublishVideoFrame();
            using MediaBuffer png = PngEncoder.Encode(frame, new(100_000));
            string picture = vml ? $"""
                <w:p><w:r><w:pict xmlns:v="urn:schemas-microsoft-com:vml" xmlns:o="urn:schemas-microsoft-com:office:office">
                  <v:shapetype id="picture-type"/><v:shape type="#picture-type" style="width:20pt; height:20pt">
                    <v:imagedata o:relid="picture" cropleft="{left}"/>
                  </v:shape>
                </w:pict></w:r></w:p>
                """ : WordTestInput.PictureBody.Replace("<a:stretch>", $"<a:srcRect l='{left}'/><a:stretch>", StringComparison.Ordinal);
            WordDocument document = WordReader.Read(WordTestInput.Create(picture, picture: png.Memory.ToArray()));
            WordLayout layout = WordRenderer.Layout(document, new() { Text = new() { SubstituteMissingFonts = true } });
            using PixelBuffer page = await WordRenderer.RenderAsync(layout, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(blue, page[83, 82]);
            Assert.Equal(blue, page[91, 82]);
            Assert.Equal(new Rgba32(255, 255, 255), page[67, 82]);
            Assert.Equal(new Rgba32(255, 255, 255), page[93, 82]);
        }

        [Fact]
        public async Task AbsoluteVmlPictureUsesItsPagePosition()
        {
            using PixelBuffer source = new(2, 2);
            Rgba32 red = new(255, 0, 0);
            source.Clear(red);
            using VideoFrame frame = source.PublishVideoFrame();
            using MediaBuffer png = PngEncoder.Encode(frame, new(100_000));
            const string picture = """
                <w:p><w:r><w:pict xmlns:v="urn:schemas-microsoft-com:vml">
                  <v:shape style="position:absolute;mso-position-horizontal-relative:page;mso-position-vertical-relative:page;
                       margin-left:10pt;margin-top:20pt;width:16px;height:12pt;z-index:1">
                    <v:imagedata r:id="picture"/>
                  </v:shape>
                </w:pict></w:r></w:p>
                """;
            WordDocument document = WordReader.Read(WordTestInput.Create(picture, picture: png.Memory.ToArray()));
            WordLayout layout = WordRenderer.Layout(document, new() { Text = new() { SubstituteMissingFonts = true } });
            using PixelBuffer page = await WordRenderer.RenderAsync(layout, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(red, page[10, 20]);
            Assert.Equal(red, page[21, 31]);
            Assert.Equal(new Rgba32(255, 255, 255), page[22, 31]);
        }
    }
}
