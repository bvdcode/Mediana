// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using Mediana.Documents.OfficeArt;
using Mediana.Drawing;
using System.Numerics;
using static Mediana.Documents.CompoundOffice.PublisherBlocks;

namespace Mediana.Documents.CompoundOffice
{
    internal class PublisherOfficeArt(ReadOnlyMemory<byte> stream, PublisherContents document, QuillText text,
        WordReaderOptions limits, CancellationToken token)
    {
        private const int DrawingGroup = 0xf000, Drawing = 0xf002, ShapeGroup = 0xf003, Shape = 0xf004;
        private const int ShapeProperties = 0xf00a, Options = 0xf00b, ClientAnchor = 0xf010, ClientData = 0xf011;
        private int _records;
        private readonly HashSet<int> _placedStories = [];

        internal WordLayout Layout(int page, WordLayoutOptions layoutOptions)
        {
            HashSet<int> selected = new(document.Shapes(page));
            List<WordPaint> paint = [];
            HashSet<string> warnings = new(StringComparer.Ordinal);
            WordFonts fonts = new(layoutOptions, warnings, token);
            WordFlowBuilder layout = new(new WordTextLayouter(fonts, token), token);
            Draw(stream, selected, layout, paint, 0);
            if (selected.Count != 0) { throw new NotSupportedException("Publisher page uses shapes without supported OfficeArt anchors."); }
            return new([new(document.Size, paint.AsReadOnly())], Array.AsReadOnly(warnings.ToArray()));
        }

        private void Draw(ReadOnlyMemory<byte> data, HashSet<int> selected, WordFlowBuilder layout, List<WordPaint> paint, int depth)
        {
            if (depth > 4) { throw new NotSupportedException("Nested Publisher shape groups are not supported."); }
            foreach (OfficeArtRecord entry in Records(data, depth == 0))
            {
                switch (entry.Type)
                {
                    case Drawing:
                    case ShapeGroup:
                        if (entry.Version != 15) { throw new InvalidDataException("Invalid Publisher OfficeArt container."); }
                        Draw(entry.Data, selected, layout, paint, depth + 1);
                        break;
                    case Shape:
                        if (entry.Version != 15) { throw new InvalidDataException("Invalid Publisher OfficeArt shape container."); }
                        DrawShape(entry.Data, selected, layout, paint);
                        break;
                }
            }
        }

        private void DrawShape(ReadOnlyMemory<byte> data, HashSet<int> selected, WordFlowBuilder layout, List<WordPaint> paint)
        {
            OfficeArtRecord[] records = Records(data).ToArray();
            OfficeArtRecord identity = records.FirstOrDefault(entry => entry.Type == ClientData);
            if (identity.Data.IsEmpty) { return; }
            int shape = Field(ClientFields(identity.Data), 0x6801);
            if (!selected.Remove(shape)) { return; }
            OfficeArtRecord type = records.FirstOrDefault(entry => entry.Type == ShapeProperties);
            OfficeArtRecord anchor = records.FirstOrDefault(entry => entry.Type == ClientAnchor);
            Dictionary<int, int> position = ClientFields(anchor.Data);
            double x = Points(Required(position, 0x2001)) + document.Size.Width / 2;
            double y = Points(Required(position, 0x2002)) + document.Size.Height / 2;
            double width = Points(Required(position, 0x2003)) + document.Size.Width / 2 - x;
            double height = Points(Required(position, 0x2004)) + document.Size.Height / 2 - y;
            if (width < 0 || height < 0) { throw new InvalidDataException("Invalid Publisher shape bounds."); }

            OfficeArtRecord primary = records.FirstOrDefault(entry => entry.Type == Options);
            Dictionary<int, int> properties = ReadOptions(primary);
            int flags = I32(type.Data.Span, 4);
            List<WordPaint> commands = [];
            DrawOutline(type.Instance, flags, properties, width, height, commands);
            int textId = document.TextId(shape);
            if (textId != 0) { DrawText(properties, textId, width, height, layout, commands); }

            double rotation = Field(properties, 4) / 65_536d;
            Vector2 center = new((float)(width / 2), (float)(height / 2));
            Matrix3x2 transform = Matrix3x2.CreateRotation((float)(rotation * Math.PI / 180), center)
                * Matrix3x2.CreateTranslation((float)x, (float)y);
            paint.Add(new WordTransformPaint(commands.AsReadOnly(), transform));
        }

        private void DrawOutline(int type, int flags, Dictionary<int, int> properties, double width, double height, List<WordPaint> output)
        {
            if (properties.ContainsKey(0x104)) { throw new NotSupportedException("Publisher OfficeArt pictures are not supported."); }
            bool line = type == 20;
            VectorPath path = new();
            switch (type)
            {
                case 1 or 202: path.Rectangle(0, 0, (float)width, (float)height); break;
                case 20:
                    float x1 = (flags & 0x40) == 0 ? 0 : (float)width, y1 = (flags & 0x80) == 0 ? 0 : (float)height;
                    path.MoveTo(x1, y1).LineTo((float)width - x1, (float)height - y1);
                    break;
                default: throw new NotSupportedException("Unsupported Publisher OfficeArt shape type: " + type);
            }
            Rgba32? fill = !line && Enabled(properties, 0x1bf, 4) && properties.TryGetValue(0x181, out int fillColor)
                ? document.Color(fillColor) : null;
            if (fill is not null && Field(properties, 0x180) != 0) { throw new NotSupportedException("Unsupported Publisher shape fill."); }
            Rgba32? stroke = Enabled(properties, 0x1ff, 3) && properties.TryGetValue(0x1c0, out int lineColor)
                ? document.Color(lineColor) : null;
            if (fill is null && stroke is null) { return; }
            double strokeWidth = Points(Field(properties, 0x1cb));
            output.Add(new WordShapePaint(path, fill, stroke, strokeWidth));
        }

        private void DrawText(Dictionary<int, int> properties, int id, double width, double height, WordFlowBuilder layout, List<WordPaint> output)
        {
            if (!_placedStories.Add(id)) { throw new NotSupportedException("Linked Publisher text frames are not supported."); }
            double left = Inset(0x81), top = Inset(0x82);
            double innerWidth = width - left - Inset(0x83), innerHeight = height - top - Inset(0x84);
            if (innerWidth <= 0 || innerHeight <= 0) { return; }
            (IReadOnlyList<WordPaint> commands, double used) = WordFlowBuilder.Stack(layout.Build(text.ReadStory(id), innerWidth));
            double extra = Math.Max(0, innerHeight - used);
            double vertical = Field(properties, 0x87) switch
            {
                0 => 0,
                1 => extra / 2,
                2 => extra,
                _ => throw new NotSupportedException("Unsupported Publisher text anchor.")
            };
            output.Add(new WordGroupPaint([new WordGroupPaint(commands, 0, vertical)], left, top, innerWidth, innerHeight));
            double Inset(int field) => Points(properties.GetValueOrDefault(field, 36_576));
        }

        private IEnumerable<OfficeArtRecord> Records(ReadOnlyMemory<byte> data, bool topLevel = false)
        {
            for (int position = 0; position < data.Length;)
            {
                token.ThrowIfCancellationRequested();
                if (++_records > limits.MaximumBlocks) { throw new InvalidDataException("Publisher OfficeArt exceeds MaximumBlocks."); }
                OfficeArtRecord record = OfficeArtRecord.Read(data, ref position);
                yield return record;
                if (topLevel && position < data.Length && record.Type is Drawing or DrawingGroup)
                { _ = Span(data.Span, position, 4); position += 4; }
            }
        }

        private static Dictionary<int, int> ClientFields(ReadOnlyMemory<byte> record)
        {
            ReadOnlySpan<byte> bytes = record.Span;
            Dictionary<int, int> result = [];
            if (bytes.IsEmpty) { return result; }
            if (bytes.Length != I32(bytes, 0) || (bytes.Length - 4) % 6 != 0)
            { throw new InvalidDataException("Invalid Publisher OfficeArt client record."); }
            for (int i = 4; i < bytes.Length; i += 6) { result[U16(bytes, i)] = I32(bytes, i + 2); }
            return result;
        }

        private static Dictionary<int, int> ReadOptions(OfficeArtRecord options)
        {
            Dictionary<int, int> properties = [];
            ReadOnlySpan<byte> data = options.Data.Span;
            _ = Span(data, 0, options.Instance * 6);
            for (int i = 0; i < options.Instance; i++)
            {
                int id = U16(data, i * 6);
                if ((id & 0x8000) == 0) { properties[id & 0x3fff] = I32(data, i * 6 + 2); }
            }
            return properties;
        }

        private static bool Enabled(Dictionary<int, int> options, int field, int bit)
        {
            int flags = Field(options, field);
            return (flags & (1 << (16 + bit))) == 0 || (flags & (1 << bit)) != 0;
        }

        private static int Field(Dictionary<int, int> fields, int key) => fields.GetValueOrDefault(key);

        private static int Required(Dictionary<int, int> fields, int key) => fields.TryGetValue(key, out int value) ? value
            : throw new NotSupportedException("Publisher shape uses an unsupported anchor.");
    }
}
