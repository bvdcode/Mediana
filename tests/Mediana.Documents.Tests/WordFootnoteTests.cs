// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using Mediana.Drawing;
using Mediana.Tests;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class WordFootnoteTests
    {
        [Fact]
        public async Task FootnotesShareTheirReferenceNumbersAndRenderAtThePageBottom()
        {
            const string styles = "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii='Canada1500'/></w:rPr></w:rPrDefault></w:docDefaults>";
            const string settings = "<w:footnotePr><w:numStart w:val='7'/></w:footnotePr>";
            string body = Paragraph("Alpha", 42) + Paragraph("Beta", 12);
            string definitions = Definition("Second", 12) + Definition("First", 42);
            WordDocument document = WordReader.Read(WordTestInput.Create(body, styles, footnotes: definitions, settings: settings));
            WordFootnoteReference[] references = document.Sections.Single().Blocks.OfType<WordParagraph>()
                .SelectMany(block => block.Content).OfType<WordFootnoteReference>().ToArray();
            Assert.Equal(new[] { "7", "8" }, references.Select(reference => reference.Note.Label));
            foreach (WordFootnoteReference reference in references)
            {
                WordParagraph note = Assert.IsType<WordParagraph>(Assert.Single(reference.Note.Blocks));
                Assert.Equal(reference.Note.Label, Assert.IsType<WordText>(note.Content[0]).Text);
            }
            WordLayout layout = WordRenderer.Layout(document);
            Assert.Equal(1, layout.PageCount);
            using PixelBuffer raster = await WordRenderer.RenderAsync(layout, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Contains(Enumerable.Range(raster.Height * 4 / 5, 70),
                y => Enumerable.Range(72, 80).Any(x => raster[x, y].R < 128));
        }

        private static string Paragraph(string text, int id) =>
            $"<w:p><w:r><w:t>{text}</w:t></w:r><w:r><w:footnoteReference w:id='{id}'/></w:r></w:p>";

        private static string Definition(string text, int id) =>
            $"<w:footnote w:id='{id}'><w:p><w:r><w:footnoteRef/></w:r><w:r><w:t> {text}</w:t></w:r></w:p></w:footnote>";
    }
}
