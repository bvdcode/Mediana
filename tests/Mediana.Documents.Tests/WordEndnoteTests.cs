// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using Mediana.Drawing;
using Mediana.Tests;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class WordEndnoteTests
    {
        private const string Styles = "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii='Canada1500'/></w:rPr></w:rPrDefault></w:docDefaults>";
        private const string Superscript = "<w:rPr><w:vertAlign w:val='superscript'/></w:rPr>";

        [Theory]
        [InlineData(null, "i", "ii")]
        [InlineData("<w:endnotePr><w:numFmt w:val='decimal'/><w:numStart w:val='7'/></w:endnotePr>", "7", "8")]
        public async Task EndnotesPaintTheSameNumbersAsTheirReferences(string? settings, string first, string second)
        {
            string body = Reference(42, "Alpha") + Reference(7, "Beta") + Reference(42, "Again");
            string notes = Note(7, "Second note") + Note(100, "Unused note") + Note(42, "First note");
            WordDocument document = WordReader.Read(WordTestInput.Create(body, Styles, endnotes: notes, settings: settings));
            WordLayout layout = WordRenderer.Layout(document);
            Assert.Equal(1, layout.PageCount);
            using PixelBuffer actual = await WordRenderer.RenderAsync(layout, 1, new() { Dpi = 72, Supersampling = 1 });

            string expected = Paragraph(Text("Alpha") + Text(first, Superscript))
                + Paragraph(Text("Beta") + Text(second, Superscript))
                + Paragraph(Text("Again") + Text(first, Superscript))
                + Paragraph(Text(first, Superscript) + Text(" First note"))
                + Paragraph(Text(second, Superscript) + Text(" Second note"));
            using PixelBuffer literal = await WordRenderer.RenderAsync(WordReader.Read(WordTestInput.Create(expected, Styles)), 1,
                new() { Dpi = 72, Supersampling = 1 });
            Assert.True(actual.Pixels.Span.SequenceEqual(literal.Pixels.Span));
        }

        [Fact]
        public async Task AFootnoteMarkerInTheBodyDoesNotCreateOrChangeText()
        {
            string text = Text("First") + Text(" second");
            WordDocument document = WordReader.Read(WordTestInput.Create(
                Paragraph(Text("First") + "<w:r><w:footnoteRef/></w:r>" + Text(" second")), Styles));
            using PixelBuffer actual = await WordRenderer.RenderAsync(document, 1, new() { Dpi = 72, Supersampling = 1 });
            using PixelBuffer expected = await WordRenderer.RenderAsync(WordReader.Read(WordTestInput.Create(Paragraph(text), Styles)), 1,
                new() { Dpi = 72, Supersampling = 1 });
            Assert.True(actual.Pixels.Span.SequenceEqual(expected.Pixels.Span));
        }

        [Fact]
        public void AnUnresolvedReferenceReportsItsEndnoteId()
        {
            InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
                WordReader.Read(WordTestInput.Create(Reference(42, "Alpha"), Styles, endnotes: Note(7, "Other note"))));
            Assert.Equal("Missing Word endnote with ID 42.", error.Message);
        }

        private static string Reference(int id, string text) =>
            Paragraph(Text(text) + $"<w:r>{Superscript}<w:endnoteReference w:id='{id}'/></w:r>");
        private static string Note(int id, string text) =>
            $"<w:endnote w:id='{id}'>" + Paragraph($"<w:r>{Superscript}<w:endnoteRef/></w:r>" + Text(" " + text)) + "</w:endnote>";
        private static string Paragraph(string runs) => "<w:p>" + runs + "</w:p>";
        private static string Text(string value, string properties = "") =>
            $"<w:r>{properties}<w:t xml:space='preserve'>{value}</w:t></w:r>";
    }
}
