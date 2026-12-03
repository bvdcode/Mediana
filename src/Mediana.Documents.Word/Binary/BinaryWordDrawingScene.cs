// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OfficeArt;
using Mediana.Drawing;
using System.Globalization;
using System.Numerics;
using static Mediana.Documents.Word.BinaryWordData;

namespace Mediana.Documents.Word
{
    internal class BinaryWordDrawingScene
    {
        private const int DrawingGroup = 0xf000, BlipStore = 0xf001, Drawing = 0xf002, ShapeGroup = 0xf003, Shape = 0xf004;
        private const int GroupBounds = 0xf009, ShapeProperties = 0xf00a, Options = 0xf00b, ChildAnchor = 0xf00f;
        private readonly Dictionary<int, (OfficeArtRecord Shape, OfficeArtRecord Group, uint Order)> _shapes = [];
        private readonly Dictionary<int, (string Format, ReadOnlyMemory<byte> Bytes)?> _images = [];
        private readonly OfficeArtRecord[] _store;
        private readonly ReadOnlyMemory<byte> _delay;
        private readonly CancellationToken _token;
        private readonly int _maximumRecords;
        private int _shapeCount;
        private int _recordCount;

        internal BinaryWordDrawingScene(ReadOnlyMemory<byte> drawings, ReadOnlyMemory<byte> delay, int maximumRecords, int maximumPictures, CancellationToken token)
        {
            _token = token;
            _maximumRecords = maximumRecords;
            _delay = delay;
            int position = 0;
            OfficeArtRecord group = OfficeArtRecord.Read(drawings, ref position);
            if ((group.Type, group.Version) != (DrawingGroup, 15)) { throw new InvalidDataException("Invalid binary Word drawing group."); }
            OfficeArtRecord store = Find(group.Data, BlipStore);
            if (store.Instance > maximumPictures) { throw new InvalidDataException("Binary Word exceeds its drawing picture limit."); }
            _store = store.Data.IsEmpty ? [] : Children(store.Data).Take(store.Instance + 1).ToArray();
            if (_store.Length != store.Instance) { throw new InvalidDataException("Invalid binary Word BLIP store size."); }
            HashSet<byte> stories = [];
            while (position < drawings.Length)
            {
                token.ThrowIfCancellationRequested();
                byte label = drawings.Span[position++];
                OfficeArtRecord page = OfficeArtRecord.Read(drawings, ref position);
                if (label > 1 || !stories.Add(label) || (page.Type, page.Version) != (Drawing, 15))
                { throw new InvalidDataException("Invalid binary Word drawing story."); }
                Index(page.Data, 0);
            }
        }

        internal (IReadOnlyList<WordPaint> Paint, uint Order) Paint(BinaryWordDrawingPlacement placement, WordRunFormat format)
        {
            if (!_shapes.TryGetValue(placement.ShapeId, out (OfficeArtRecord Shape, OfficeArtRecord Group, uint Order) found))
            { throw new InvalidDataException("Missing binary Word drawing shape."); }
            IReadOnlyList<WordPaint> commands = found.Group.Data.IsEmpty
                ? PaintShape(found.Shape, placement.Width, placement.Height, format)
                : PaintGroup(found.Group, placement.Width, placement.Height, format, 0);
            return (commands, found.Order);
        }

        private void Index(ReadOnlyMemory<byte> container, int depth)
        {
            if (depth > 32) { throw new InvalidDataException("Binary Word drawing groups are nested too deeply."); }
            foreach (OfficeArtRecord shape in Children(container))
            {
                switch (shape.Type)
                {
                    case Shape: IndexShape(shape, default); break;
                    case ShapeGroup:
                        OfficeArtRecord leader = Find(shape.Data, Shape);
                        IndexShape(leader, shape);
                        Index(shape.Data, depth + 1);
                        break;
                }
            }
        }

        private void IndexShape(OfficeArtRecord shape, OfficeArtRecord group)
        {
            OfficeArtRecord head = Find(shape.Data, ShapeProperties);
            if (head.Data.Length != 8) { throw new InvalidDataException("Invalid binary Word drawing shape properties."); }
            if ((I32(head.Data.Span, 4) & 1) != 0 && group.Data.IsEmpty) { return; }
            int id = I32(head.Data.Span, 0);
            if (++_shapeCount > _maximumRecords || !_shapes.TryAdd(id, (shape, group, (uint)_shapeCount)))
            { throw new InvalidDataException("Duplicate or excessive binary Word shapes."); }
        }

        private IReadOnlyList<WordPaint> PaintGroup(OfficeArtRecord group, double width, double height, WordRunFormat format, int depth)
        {
            if (depth > 32) { throw new InvalidDataException("Binary Word drawing groups are nested too deeply."); }
            OfficeArtRecord leader = Find(group.Data, Shape);
            OfficeArtRecord coordinates = Find(leader.Data, GroupBounds);
            (double left, double top, double groupWidth, double groupHeight) = Box(coordinates.Data.Span);
            if (groupWidth <= 0 || groupHeight <= 0) { throw new InvalidDataException("Invalid binary Word drawing group bounds."); }

            double sx = width / groupWidth, sy = height / groupHeight;
            List<WordPaint> paint = [];
            bool first = true;
            foreach (OfficeArtRecord child in Children(group.Data))
            {
                if (first) { first = false; continue; }
                OfficeArtRecord geometry = child.Type == ShapeGroup ? Find(child.Data, Shape) : child;
                if (geometry.Type != Shape) { continue; }
                OfficeArtRecord anchor = Find(geometry.Data, ChildAnchor);
                if (anchor.Data.Length != 16) { throw new NotSupportedException("Unsupported binary Word nested drawing placement."); }
                (double x, double y, double w, double h) = Box(anchor.Data.Span);
                IReadOnlyList<WordPaint> local = child.Type == ShapeGroup
                    ? PaintGroup(child, w * sx, h * sy, format, depth + 1) : PaintShape(child, w * sx, h * sy, format);
                paint.Add(new WordGroupPaint(local, (x - left) * sx, (y - top) * sy));
            }
            return paint.AsReadOnly();
        }

        private IReadOnlyList<WordPaint> PaintShape(OfficeArtRecord shape, double width, double height, WordRunFormat format)
        {
            OfficeArtRecord head = Find(shape.Data, ShapeProperties);
            if (head.Data.Length != 8) { throw new InvalidDataException("Invalid binary Word drawing shape properties."); }
            int flags = I32(head.Data.Span, 4);
            Dictionary<int, int> entries = Find(shape.Data, Options).ScalarProperties();
            int flipX = flags & 0x40, flipY = flags & 0x80;
            List<WordPaint> paint = [];
            int index = entries.GetValueOrDefault(0x104);
            if (index != 0)
            {
                if (ReadPicture(index) is { } source)
                {
                    string name = "doc-drawing-image-" + index.ToString(CultureInfo.InvariantCulture) + "." + source.Format;
                    WordPicture image = new(name, source.Bytes, width, height, format, BinaryWordPictures.Crop(shape.Data));
                    paint.Add(new WordImagePaint(image, 0, 0));
                }
                else { paint.Add(new WordUnsupportedPaint("The page contains an unsupported floating OfficeArt image.")); }
            }
            bool hasFill = Flag(entries, 0x1bf, 4, head.Instance != 75 && head.Instance != 20);
            bool hasLine = Flag(entries, 0x1ff, 3, head.Instance != 75);
            if (hasFill || hasLine)
            {
                VectorPath path = new();
                switch (head.Instance)
                {
                    case 1 or 75: path.Rectangle(0, 0, (float)width, (float)height); break;
                    case 20: path.MoveTo(0, 0).LineTo((float)width, (float)height); break;
                    default: return [new WordUnsupportedPaint("The page contains an unsupported floating OfficeArt shape type " + head.Instance + ".")];
                }
                if (hasFill && entries.GetValueOrDefault(0x180) != 0)
                { return [new WordUnsupportedPaint("The page contains an unsupported OfficeArt fill.")]; }
                Rgba32? fill = hasFill && paint.Count == 0 ? Color(entries.GetValueOrDefault(0x181, 0xffffff)) : null;
                Rgba32? line = hasLine ? Color(entries.GetValueOrDefault(0x1c0)) : null;
                paint.Add(new WordShapePaint(path, fill, line, entries.GetValueOrDefault(0x1cb, 9525) / 12_700d));
            }
            double rotation = entries.GetValueOrDefault(4) / 65_536d;
            if (flipX == 0 && flipY == 0 && rotation == 0) { return paint.AsReadOnly(); }
            Vector2 center = new((float)(width / 2), (float)(height / 2));
            Matrix3x2 transform = Matrix3x2.CreateScale(flipX == 0 ? 1 : -1, flipY == 0 ? 1 : -1, center)
                * Matrix3x2.CreateRotation((float)(rotation * Math.PI / 180), center);
            return [new WordTransformPaint(paint.AsReadOnly(), transform)];
        }

        private (string Format, ReadOnlyMemory<byte> Bytes)? ReadPicture(int index)
        {
            if (index < 1 || index > _store.Length) { throw new InvalidDataException("Invalid binary Word image-store reference."); }
            if (!_images.TryGetValue(index, out (string Format, ReadOnlyMemory<byte> Bytes)? picture))
            {
                picture = OfficeArtPicture.Raster(OfficeArtPicture.Resolve(_store[index - 1], _delay));
                _images.Add(index, picture);
            }
            return picture;
        }

        private static Rgba32 Color(int value)
        {
            if ((uint)value > 0xffffff) { throw new NotSupportedException("Unsupported binary Word OfficeArt color reference."); }
            return new((byte)value, (byte)(value >> 8), (byte)(value >> 16));
        }

        private static bool Flag(Dictionary<int, int> entries, int field, int bit, bool defaultValue)
        {
            int flags = entries.GetValueOrDefault(field);
            if ((flags & (1 << (16 + bit))) == 0) { return defaultValue; }
            return (flags & (1 << bit)) != 0;
        }

        private static (double X, double Y, double Width, double Height) Box(ReadOnlySpan<byte> data)
        {
            int left = I32(data, 0), top = I32(data, 4), right = I32(data, 8), bottom = I32(data, 12);
            if (left > right || top > bottom) { throw new InvalidDataException("Invalid binary Word drawing rectangle."); }
            return (left, top, (double)right - left, (double)bottom - top);
        }

        private OfficeArtRecord Find(ReadOnlyMemory<byte> container, int type) => Children(container).FirstOrDefault(record => record.Type == type);

        private IEnumerable<OfficeArtRecord> Children(ReadOnlyMemory<byte> container)
        {
            for (int position = 0; position < container.Length;)
            {
                _token.ThrowIfCancellationRequested();
                if (++_recordCount > _maximumRecords * 32L) { throw new InvalidDataException("Binary Word drawing records exceed the limit."); }
                yield return OfficeArtRecord.Read(container, ref position);
            }
        }
    }
}
