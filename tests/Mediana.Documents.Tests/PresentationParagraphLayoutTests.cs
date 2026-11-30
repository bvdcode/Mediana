// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Presentation;
using Mediana.Drawing;
using Mediana.Tests;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class PresentationParagraphLayoutTests
    {
        [Fact]
        public async Task AutomaticNumbersContinueAcrossNestedLevels()
        {
            string numbered = Paragraph("Alpha", "<a:pPr><a:buAutoNum type='arabicPeriod' startAt='3'/></a:pPr>")
                + Paragraph("Beta", "<a:pPr lvl='1'><a:buAutoNum type='arabicPeriod'/></a:pPr>")
                + Paragraph("Gamma", "<a:pPr><a:buAutoNum type='arabicPeriod'/></a:pPr>");
            string literal = Paragraph("3. Alpha", "") + Paragraph("1. Beta", "<a:pPr lvl='1'/>") + Paragraph("4. Gamma", "");
            using PixelBuffer actual = await Render(numbered);
            using PixelBuffer expected = await Render(literal);
            Assert.True(actual.Pixels.Span.SequenceEqual(expected.Pixels.Span));
        }

        [Fact]
        public async Task ExplicitTabMovesTheFollowingGlyphToTheDeclaredPosition()
        {
            using PixelBuffer tabbed = await Render(Paragraph("A\tB", "<a:pPr><a:tabLst><a:tab pos='508000' algn='l'/></a:tabLst></a:pPr>"));
            using PixelBuffer compact = await Render(Paragraph("AB", ""));
            Assert.InRange(RightmostBlack(tabbed), 61, 70);
            Assert.InRange(RightmostBlack(compact), 30, 39);
        }

        [Fact]
        public async Task ZeroWidthTextKeepsTheOtherSlideShapes()
        {
            using PixelBuffer pixels = await Render(Paragraph("Narrow text", "<a:pPr marL='1270000'/>"));
            Assert.Equal(new Rgba32(255, 0, 0), pixels[5, 5]);
        }

        private static async Task<PixelBuffer> Render(string paragraphs)
        {
            using PresentationDocument document = PresentationReader.Open(PresentationTestData.Create(titleParagraphs: paragraphs));
            return await PresentationRenderer.RenderAsync(document, 0, new() { Dpi = 72, Supersampling = 1 });
        }

        private static string Paragraph(string text, string properties) => $"<a:p>{properties}<a:r><a:t>{text}</a:t></a:r></a:p>";

        private static int RightmostBlack(PixelBuffer pixels)
        {
            int right = 0;
            for (int y = 15; y < 55; y++)
            {
                for (int x = 0; x < pixels.Width; x++)
                {
                    Rgba32 pixel = pixels[x, y];
                    if (pixel.R < 80 && pixel.G < 80 && pixel.B < 80)
                    {
                        right = Math.Max(right, x);
                    }
                }
            }
            return right;
        }
    }
}
