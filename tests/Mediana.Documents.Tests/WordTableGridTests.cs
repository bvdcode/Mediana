// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using Mediana.Drawing;
using Mediana.Tests;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class WordTableGridTests
    {
        private const string Grid = "<w:tblGrid><w:gridCol w:w='1440'/><w:gridCol w:w='1440'/><w:gridCol w:w='1440'/></w:tblGrid>";
        private const string Page = "<w:sectPr><w:pgSz w:w='8640' w:h='8640'/><w:pgMar w:top='720' w:left='720' w:right='720' w:bottom='720'/></w:sectPr>";

        [Fact]
        public void RowAndCellContentControlsPreserveTheDeclaredGrid()
        {
            string table = "<w:tbl>" + Grid + """
                <w:sdt><w:sdtPr/><w:sdtContent><w:tr>
                  <w:sdt><w:sdtPr/><w:sdtContent>
                    <w:tc><w:tcPr><w:gridSpan w:val='2'/></w:tcPr><w:p><w:r><w:t>Wrapped</w:t></w:r></w:p></w:tc>
                  </w:sdtContent></w:sdt>
                  <w:tc><w:p><w:r><w:t>Direct</w:t></w:r></w:p></w:tc>
                </w:tr></w:sdtContent></w:sdt></w:tbl>
                """;
            WordDocument document = WordReader.Read(WordTestInput.Create(table, page: Page));
            Assert.Collection(document.ReadText(), wrapped =>
            {
                Assert.Equal("Wrapped", wrapped.Text);
                Assert.Equal(new DocumentTextPathSegment(DocumentTextNodeKind.Cell, 0), wrapped.Path[^2]);
            }, direct =>
            {
                Assert.Equal("Direct", direct.Text);
                Assert.Equal(new DocumentTextPathSegment(DocumentTextNodeKind.Cell, 2), direct.Path[^2]);
            });
        }

        [Fact]
        public async Task EmptyNarrowCellKeepsItsDeclaredWidthAndFill()
        {
            const string Table = """
                <w:tbl><w:tblGrid><w:gridCol w:w='100'/><w:gridCol w:w='1440'/></w:tblGrid><w:tr>
                  <w:tc><w:tcPr><w:shd w:val='clear' w:fill='00AA00'/></w:tcPr><w:p/></w:tc>
                  <w:tc><w:p><w:r><w:t>Wide cell</w:t></w:r></w:p></w:tc>
                </w:tr></w:tbl>
                """;
            WordDocument document = WordReader.Read(WordTestInput.Create(Table, page: Page));
            WordLayout layout = WordRenderer.Layout(document, new() { Text = new() { SubstituteMissingFonts = true } });
            using PixelBuffer page = await WordRenderer.RenderAsync(layout, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(0, 170, 0), page[39, 40]);
            Assert.Equal(new Rgba32(255, 255, 255), page[42, 40]);
        }

        [Fact]
        public async Task OmittedColumnsKeepTheCellAtItsGridPosition()
        {
            WordDocument document = WordReader.Read(WordTestInput.Create("<w:tbl>" + Grid + """
                <w:tr><w:trPr><w:gridBefore w:val='1'/><w:gridAfter w:val='1'/><w:trHeight w:val='480' w:hRule='exact'/></w:trPr>
                  <w:tc><w:tcPr><w:shd w:val='clear' w:fill='00AA00'/></w:tcPr><w:p><w:r><w:t>Middle</w:t></w:r></w:p></w:tc>
                </w:tr></w:tbl>
                """, page: Page));

            DocumentTextBlock block = Assert.Single(document.ReadText());
            Assert.Equal(new DocumentTextPathSegment(DocumentTextNodeKind.Cell, 1), block.Path[^2]);
            WordLayout layout = WordRenderer.Layout(document, new() { Text = new() { SubstituteMissingFonts = true } });
            using PixelBuffer image = await WordRenderer.RenderAsync(layout, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(255, 255, 255), image[76, 54]);
            Assert.Equal(new Rgba32(0, 170, 0), image[144, 54]);
            Assert.Equal(new Rgba32(255, 255, 255), image[220, 54]);
        }

        [Theory]
        [InlineData("-1", "3")]
        [InlineData("1", "2")]
        [InlineData("0", "1")]
        public void RejectsAnInconsistentRowGrid(string before, string after)
        {
            string row = $"<w:tr><w:trPr><w:gridBefore w:val='{before}'/><w:gridAfter w:val='{after}'/></w:trPr><w:tc><w:p/></w:tc></w:tr>";
            Assert.Throws<InvalidDataException>(() => WordReader.Read(WordTestInput.Create("<w:tbl>" + Grid + row + "</w:tbl>")));
        }

        [Fact]
        public async Task VerticalMergeKeepsItsFillAndDropsTheInternalBorder()
        {
            WordDocument document = WordReader.Read(WordTestInput.Create("<w:tbl>" + """
                <w:tblPr><w:tblBorders><w:insideH w:val='single' w:sz='16' w:color='000000'/></w:tblBorders></w:tblPr>
                """ + Grid + """
                <w:tr><w:trPr><w:trHeight w:val='480' w:hRule='exact'/></w:trPr>
                  <w:tc><w:tcPr><w:gridSpan w:val='2'/><w:vMerge w:val='restart'/><w:shd w:val='clear' w:fill='00AA00'/></w:tcPr>
                    <w:p><w:r><w:t>Merged</w:t></w:r></w:p></w:tc>
                  <w:tc><w:p/></w:tc>
                </w:tr>
                <w:tr><w:trPr><w:trHeight w:val='480' w:hRule='exact'/></w:trPr>
                  <w:tc><w:tcPr><w:gridSpan w:val='2'/><w:vMerge/></w:tcPr><w:p/></w:tc>
                  <w:tc><w:p><w:r><w:t>Beside the merge</w:t></w:r></w:p></w:tc>
                </w:tr>
                </w:tbl>
                """, page: Page));
            DocumentTextBlock beside = Assert.Single(document.ReadText(), block => block.Text == "Beside the merge");
            Assert.Equal(new DocumentTextPathSegment(DocumentTextNodeKind.Cell, 2), beside.Path[^2]);
            WordLayout layout = WordRenderer.Layout(document, new() { Text = new() { SubstituteMissingFonts = true } });
            using PixelBuffer image = await WordRenderer.RenderAsync(layout, 1, new() { Dpi = 72, Supersampling = 1 });
            Assert.Equal(new Rgba32(0, 170, 0), image[90, 59]);
            Assert.Equal(new Rgba32(0, 170, 0), image[90, 75]);
            Assert.Equal(new Rgba32(0, 0, 0), image[240, 59]);
        }

        [Theory]
        [InlineData("continue", "2")]
        [InlineData("restart", "1")]
        public void RejectsContinuationWithoutTheSameGridSpan(string first, string continuationSpan)
        {
            string start = $"<w:tr><w:tc><w:tcPr><w:gridSpan w:val='2'/><w:vMerge w:val='{first}'/></w:tcPr><w:p/></w:tc><w:tc><w:p/></w:tc></w:tr>";
            string continuation = $"<w:tr><w:trPr><w:gridAfter w:val='{3 - int.Parse(continuationSpan, System.Globalization.CultureInfo.InvariantCulture)}'/></w:trPr>"
                + $"<w:tc><w:tcPr><w:gridSpan w:val='{continuationSpan}'/><w:vMerge/></w:tcPr><w:p/></w:tc></w:tr>";
            Assert.Throws<InvalidDataException>(() => WordReader.Read(WordTestInput.Create("<w:tbl>" + Grid + start + continuation + "</w:tbl>")));
        }
    }
}
