// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Documents.Word.BinaryWordData;

namespace Mediana.Documents.Word
{
    internal class BinaryWordDrawings(BinaryWordData data, WordReaderOptions options, HashSet<string> warnings, CancellationToken token)
    {
        private Dictionary<int, BinaryWordDrawingPlacement>? _anchors;
        private BinaryWordDrawingScene? _scene;

        internal WordAnchoredDrawing At(int cp, WordRunFormat format)
        {
            _anchors ??= Anchors();
            if (!_anchors.TryGetValue(cp, out BinaryWordDrawingPlacement placement))
            { throw new InvalidDataException("Binary Word drawing has no placement record."); }
            _scene ??= new(data.Table(50), data.Word, options.MaximumBlocks, options.Package.MaximumParts, token);
            (IReadOnlyList<WordPaint> paint, uint order) = _scene.Paint(placement, format);
            if (placement.Wrap != 3)
            {
                warnings.Add("Binary Word floating shapes retain their stored positions. Text wrapping around those shapes can differ.");
            }
            return new(new WordDrawing(placement.Width, placement.Height, paint, format), placement.Horizontal, placement.Vertical,
                placement.X, placement.Y, placement.Height, placement.Behind, order, null);
        }

        private Dictionary<int, BinaryWordDrawingPlacement> Anchors()
        {
            Dictionary<int, BinaryWordDrawingPlacement> result = [];
            ReadTable(data.Table(40).Span, 0, data.MainCharacters, result);
            ReadTable(data.Table(41).Span, data.HeaderStart, data.HeaderCharacters, result);
            return result;
        }

        private void ReadTable(ReadOnlySpan<byte> table, int start, int length, Dictionary<int, BinaryWordDrawingPlacement> result)
        {
            const int placementLength = 26, characterPositionLength = 4;
            if (table.IsEmpty) { return; }
            if (table.Length < characterPositionLength || (table.Length - characterPositionLength) % (placementLength + characterPositionLength) != 0)
            { throw new InvalidDataException("Invalid binary Word drawing placement table."); }
            int count = (table.Length - characterPositionLength) / (placementLength + characterPositionLength);
            if (count > options.MaximumBlocks - result.Count) { throw new InvalidDataException("Binary Word drawings exceed MaximumBlocks."); }
            for (int index = 0; index < count; index++)
            {
                token.ThrowIfCancellationRequested();
                int relative = I32(table, index * characterPositionLength);
                if (relative < 0 || relative >= length) { throw new InvalidDataException("Binary Word drawing anchor exceeds its story bounds."); }
                ReadOnlySpan<byte> area = table.Slice((count + 1) * characterPositionLength + index * placementLength, placementLength);
                int flags = U16(area, 20), wrap = (flags >> 5) & 15;
                if (wrap > 5) { throw new InvalidDataException("Invalid binary Word drawing wrap."); }
                string horizontal = ((flags >> 1) & 3) switch
                {
                    0 or 2 => "margin",
                    1 => "page",
                    _ => throw new InvalidDataException("Invalid binary Word horizontal drawing origin.")
                };
                string vertical = ((flags >> 3) & 3) switch
                {
                    0 => "margin",
                    1 => "page",
                    2 => "paragraph",
                    _ => throw new InvalidDataException("Invalid binary Word vertical drawing origin.")
                };
                double x = I32(area, 4) / 20d, y = I32(area, 8) / 20d;
                double width = I32(area, 12) / 20d - x, height = I32(area, 16) / 20d - y;
                if (width < 0 || height < 0 || width == 0 && height == 0) { throw new InvalidDataException("Invalid binary Word drawing bounds."); }
                bool behind = wrap == 3 && (flags & 0x4000) != 0;
                if (!result.TryAdd(start + relative, new(I32(area, 0), horizontal, vertical, x, y, width, height, behind, wrap)))
                { throw new InvalidDataException("Duplicate binary Word drawing anchor."); }
            }
        }
    }
}
