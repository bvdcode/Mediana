// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Png;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Documents.Word;
using Mediana.Drawing;
using System.Buffers.Binary;
using Xunit;

namespace Mediana.Documents.Tests
{
    public class BinaryWordDrawingTests
    {
        [Theory]
        [InlineData("page", 12)]
        [InlineData("paragraph", 28)]
        public async Task DelayedImageIsRenderedAtTheDocumentAnchor(string verticalOrigin, int y)
        {
            using PixelBuffer source = new(2, 2);
            Rgba32 red = new(255, 0, 0);
            source.Clear(red);
            using VideoFrame frame = source.PublishVideoFrame();
            using MediaBuffer png = PngEncoder.Encode(frame, new(100_000));

            const int delayOffset = 12, shapeId = 1025;
            byte[] storeEntry = new byte[36];
            BinaryPrimitives.WriteInt32LittleEndian(storeEntry.AsSpan(28), delayOffset);
            byte[] delay = [.. new byte[delayOffset], .. Record(0xf01e, 0x6e0, 0, [.. new byte[17], .. png.Memory.Span])];
            byte[] store = Record(0xf001, 1, 15, Record(0xf007, 6, 2, storeEntry));
            byte[] primary =
            [
                0x04, 0x41, 1, 0, 0, 0,
                0xff, 0x01, 0, 0, 8, 0
            ];
            byte[] shape = Record(0xf004, 0, 15, [.. Record(0xf00a, 75, 2, Integers(shapeId, 0xa00)), .. Record(0xf00b, 2, 3, primary)]);
            byte[] drawing = [.. Record(0xf000, 0, 15, store), 0, .. Record(0xf002, 0, 15, shape)];
            BinaryWordDrawingScene scene = new(drawing, delay, 32, 10, default);
            BinaryWordDrawingPlacement placement = new(shapeId, "margin", verticalOrigin, 3, 12, 20, 10, false, 3);
            WordRunFormat text = new();
            (IReadOnlyList<WordPaint> commands, uint order) = scene.Paint(placement, text);
            WordAnchoredDrawing anchor = new(new WordDrawing(20, 10, commands, text), "margin", verticalOrigin, 3, 12, 10, false, order, null);
            WordParagraph para = new([new WordText("Caption", text), new WordBreak(false, text), anchor], new() { Left = 30 }, text);
            WordMarginContent empty = new([], [], []);
            WordDocument doc = new([new([para], new(160, 80, 8, 8, 16, 8, 0, 0), empty, empty, WordSectionStart.NextPage, false, false)], []);

            Assert.Equal("Caption\n", Assert.Single(doc.ReadText()).Text);
            using PixelBuffer page = await WordRenderer.RenderAsync(doc, 1, new() { Dpi = 72, Supersampling = 1 },
                new() { Text = new() { SubstituteMissingFonts = true } });
            Assert.Equal(red, page[11, y]);
            Assert.Equal(red, page[30, y + 9]);
            Assert.Equal(new Rgba32(255, 255, 255), page[31, y + 9]);
        }

        [Fact]
        public void EmptyHeaderTableReportsAWarningAndMalformedLocationsStillFail()
        {
            List<string> warnings = [];
            byte[] positions = new byte[52];
            Assert.True(BinaryWordHeaders.ValidateTable(positions, 0, 1, warnings.Add).IsEmpty);
            Assert.Single(warnings);
            positions[8] = 1;
            Assert.Throws<InvalidDataException>(() => BinaryWordHeaders.ValidateTable(positions, 0, 1, warnings.Add));
            Assert.Single(warnings);
        }

        private static byte[] Record(int type, int instance, int version, byte[] payload)
        {
            byte[] header = new byte[8];
            BinaryPrimitives.WriteUInt16LittleEndian(header, (ushort)(instance * 16 + version));
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), (ushort)type);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), payload.Length);
            return [.. header, .. payload];
        }

        private static byte[] Integers(int first, int second)
        {
            byte[] values = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(values, first);
            BinaryPrimitives.WriteInt32LittleEndian(values.AsSpan(4), second);
            return values;
        }
    }
}
