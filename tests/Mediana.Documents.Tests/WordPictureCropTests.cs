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
        [InlineData("50000")]
        [InlineData("50%")]
        public async Task CropStretchesOnlyTheSelectedSourceToTheInlineBox(string left)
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
            string picture = WordTestInput.PictureBody.Replace("<a:stretch>", $"<a:srcRect l='{left}'/><a:stretch>", StringComparison.Ordinal);
            WordDocument document = WordReader.Read(WordTestInput.Create(picture, picture: png.Memory.ToArray()));
            WordLayout layout = WordRenderer.Layout(document, new() { Text = new() { SubstituteMissingFonts = true } });
            using PixelBuffer page = await WordRenderer.RenderAsync(layout, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(blue, page[83, 82]);
            Assert.Equal(blue, page[91, 82]);
            Assert.Equal(new Rgba32(255, 255, 255), page[67, 82]);
            Assert.Equal(new Rgba32(255, 255, 255), page[93, 82]);
        }
    }
}
