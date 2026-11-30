// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using Mediana.Drawing;
using Mediana.Tests;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class WordMathTests
    {
        [Fact]
        public async Task EquationPlacesASubscriptAndFractionOnDistinctBaselines()
        {
            const string styles = "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii='Canada1500'/></w:rPr></w:rPrDefault></w:docDefaults>";
            const string body = """
                <w:p><m:oMath xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math"><m:f>
                  <m:num><m:sSub><m:e><m:r><m:t>t</m:t></m:r></m:e><m:sub><m:r><m:t>r</m:t></m:r></m:sub></m:sSub></m:num>
                  <m:den><m:r><m:t>n</m:t></m:r></m:den>
                </m:f></m:oMath></w:p>
                """;
            WordLayout layout = WordRenderer.Layout(WordReader.Read(WordTestInput.Create(body, styles)));
            List<double> baselines = [];
            List<double> rules = [];
            Visit(layout.Pages[0].Paint, 0);
            double rule = Assert.Single(rules);
            Assert.Equal(3, baselines.Count);
            Assert.True(baselines[0] < baselines[1] && baselines[1] < rule && rule < baselines[2]);
            using PixelBuffer image = await WordRenderer.RenderAsync(layout, 1, new() { Dpi = 144, Supersampling = 1 });
            Assert.True(image.Pixels.Span.IndexOf((byte)0) >= 0);

            void Visit(IReadOnlyList<WordPaint> paint, double top)
            {
                foreach (WordPaint item in paint)
                {
                    switch (item)
                    {
                        case WordGroupPaint group: Visit(group.Children, top + group.Y); break;
                        case WordGlyphPaint glyph: baselines.Add(top + glyph.Baseline); break;
                        case WordRectanglePaint rectangle: rules.Add(top + rectangle.Y); break;
                    }
                }
            }
        }
    }
}
