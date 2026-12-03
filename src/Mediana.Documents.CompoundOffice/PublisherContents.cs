// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using Mediana.Drawing;
using static Mediana.Documents.CompoundOffice.PublisherBlocks;

namespace Mediana.Documents.CompoundOffice
{
    internal class PublisherContents
    {
        private const int DocumentChunk = 0x44, PageChunk = 0x43, PaletteChunk = 0x5c;
        private readonly Dictionary<int, (int Type, int Offset)> _directory = [];
        private readonly ReadOnlyMemory<byte> _stream;
        private readonly int[] _pages;
        private readonly CancellationToken _token;
        private readonly Rgba32[] _palette;
        internal WordPageSize Size { get; }

        internal PublisherContents(ReadOnlyMemory<byte> bytes, int maximumBlocks, CancellationToken token)
        {
            _stream = bytes;
            _token = token;
            if (U16(bytes.Span, 0) != 0xace8) { throw new InvalidDataException("Invalid Publisher Contents signature."); }
            if (U16(bytes.Span, 2) != 0x2c) { throw new NotSupportedException("Publisher requires the Quill and OfficeArt document format."); }
            ReadOnlyMemory<byte> trailer = Chunk(bytes, I32(bytes.Span, 0x1a));
            PublisherBlock directory = Read(trailer, token).FirstOrDefault(block => block.Type == 0x90);
            if (directory.Data.IsEmpty) { throw new InvalidDataException("Missing Publisher Contents directory."); }
            int index = 0, document = -1, palette = -1;
            foreach (PublisherBlock entry in Read(directory.Data, token))
            {
                int id = index++;
                if (index > maximumBlocks) { throw new InvalidDataException("Publisher exceeds MaximumBlocks."); }
                if (entry.Type != 0x88) { continue; }
                int type = Find(entry.Data, 0x02).Number, offset = Find(entry.Data, 0x04).Number;
                if (offset < 0 || offset >= bytes.Length) { throw new InvalidDataException("Invalid Publisher directory offset."); }
                _directory.Add(id, (type, offset));
                if (type == DocumentChunk) { document = id; }
                if (type == PaletteChunk && palette < 0) { palette = id; }
            }

            ReadOnlyMemory<byte> settings = At(document, DocumentChunk);
            ReadOnlyMemory<byte> dimensions = Find(settings, 0x12).Data;
            double width = Points(Find(dimensions, 1).Number), height = Points(Find(dimensions, 2).Number);
            if (width <= 0 || height <= 0) { throw new InvalidDataException("Invalid Publisher page dimensions."); }
            Size = new(width, height);
            int[] order = Sequence(Find(settings, 2).Data);
            _pages = order.Where(id => !IsMaster(id) && !IsSystem(id)).ToArray();
            if (_pages.Length == 0) { throw new InvalidDataException("Publisher contains no printable pages."); }
            _palette = palette < 0 ? [] : ReadPalette(Find(At(palette, PaletteChunk), 2).Data);
        }

        internal IReadOnlyList<int> Shapes(int index)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _pages.Length, nameof(index));
            int id = _pages[index];
            ReadOnlyMemory<byte> page = At(id, PageChunk);
            int master = Find(page, 0x0d).Number;
            int[] shapes = Sequence(Find(page, 2).Data);
            if (master != 0 && master != id)
            {
                return [.. Sequence(Find(At(master, PageChunk), 2).Data), .. shapes];
            }
            return shapes;
        }

        internal int TextId(int shape)
        {
            if (!_directory.TryGetValue(shape, out (int Type, int Offset) entry))
            { throw new InvalidDataException("Missing Publisher shape record."); }
            if (entry.Type is not (1 or 0x20))
            { throw new NotSupportedException($"Unsupported Publisher shape chunk 0x{entry.Type:X2}."); }
            return Find(Chunk(_stream, entry.Offset), 0x27).Number;
        }

        internal Rgba32 Color(int value)
        {
            int mode = (int)((uint)value >> 24);
            int index = value & 0xffffff;
            return mode switch
            {
                0 => DirectColor(value),
                8 when index < _palette.Length => _palette[index],
                _ => throw new NotSupportedException($"Unsupported Publisher color reference 0x{value:X8}.")
            };
        }

        private static Rgba32 DirectColor(int value) => new((byte)value, (byte)(value >> 8), (byte)(value >> 16));

        private bool IsMaster(int id) => !Find(At(id, PageChunk), 3).Data.IsEmpty;

        private bool IsSystem(int id) => id is 0x10d or 0x110 or 0x111 or 0x113 or 0x115 or 0x117
            && Find(At(id, PageChunk), 2).Data.IsEmpty;

        private int[] Sequence(ReadOnlyMemory<byte> data) =>
            Read(data, _token).Where(block => block.Type == 0x70).Select(block => block.Number).ToArray();

        private PublisherBlock Find(ReadOnlyMemory<byte> data, byte id) => Read(data, _token).FirstOrDefault(block => block.Id == id);

        private ReadOnlyMemory<byte> At(int index, int type) =>
            _directory.TryGetValue(index, out (int Type, int Offset) chunk) && chunk.Type == type
                ? Chunk(_stream, chunk.Offset) : throw new InvalidDataException("Missing Publisher content chunk.");

        private Rgba32[] ReadPalette(ReadOnlyMemory<byte> data)
        {
            return Read(data, _token).Select(block => block.Type switch
            {
                0x78 => new Rgba32(0, 0, 0),
                0x88 => DirectColor(Find(block.Data, 1).Number),
                _ => throw new NotSupportedException("Unsupported Publisher palette entry.")
            }).ToArray();
        }
    }
}
