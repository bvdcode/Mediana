// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;

namespace Mediana.Images.Xcf
{
    internal readonly ref struct XcfTileGrid
    {
        public const int TileEdge = 64;
        private const int TilePixels = TileEdge * TileEdge;
        private readonly ReadOnlySpan<byte> file;
        private readonly ReadOnlySpan<byte> table;
        private readonly int pointerSize;
        private readonly int tileDataStart;
        private readonly uint compression;

        public XcfTileGrid(XcfDocument document, int hierarchyOffset, int width, int height, int channels)
        {
            file = document.Data;
            compression = document.Compression;
            pointerSize = document.PointerSize;
            Columns = (width - 1) / TileEdge + 1;
            XcfReader hierarchy = new(file[hierarchyOffset..]);
            if (hierarchy.ReadUInt32() != width || hierarchy.ReadUInt32() != height || hierarchy.ReadUInt32() != channels)
            {
                throw new InvalidDataException("Inconsistent XCF pixel hierarchy dimensions or channel count.");
            }
            ulong levelPointer = hierarchy.ReadPointer(pointerSize);
            int level = XcfReader.Offset(levelPointer, file.Length - hierarchy.Remaining, file.Length);
            XcfReader levelReader = new(file[level..]);
            if (levelReader.ReadUInt32() != width || levelReader.ReadUInt32() != height)
            {
                throw new InvalidDataException("XCF pixel level dimensions differ from its hierarchy.");
            }
            ulong first = levelReader.ReadPointer(pointerSize);
            if (first == 0)
            {
                table = [];
                tileDataStart = 0;
                return;
            }
            long tiles = (long)Columns * ((height - 1) / TileEdge + 1);
            long tableBytes = (tiles + 1) * pointerSize;
            if (tableBytes > file.Length - level - 8) { throw new InvalidDataException("Truncated XCF tile pointer table."); }
            table = file.Slice(level + 8, (int)tableBytes);
            tileDataStart = level + 8 + (int)tableBytes;
            if (XcfReader.ReadPointer(table[^pointerSize..]) != 0) { throw new InvalidDataException("Unterminated XCF tile pointer table."); }
        }

        public static XcfTileGrid ReadLayerMask(XcfDocument document, XcfLayer layer, CancellationToken token)
        {
            if (layer.Mask == 0) { return default; }
            XcfReader reader = new(document.Data[layer.Mask..]);
            if (reader.ReadUInt32() != layer.Width || reader.ReadUInt32() != layer.Height)
            {
                throw new InvalidDataException("XCF layer mask dimensions differ from its layer.");
            }
            reader.ReadString();
            while (reader.ReadProperty(out _, out _)) { token.ThrowIfCancellationRequested(); }
            ulong hierarchy = reader.ReadPointer(document.PointerSize);
            int offset = XcfReader.Offset(hierarchy, document.Data.Length - reader.Remaining, document.Data.Length);
            return new(document, offset, layer.Width, layer.Height, 1);
        }

        public int Columns { get; }

        public ReadOnlySpan<byte> ReadTile(long index, int pixelCount, int channels, Span<byte> workspace)
        {
            int decodedLength = pixelCount * channels;
            Span<byte> decoded = workspace[..decodedLength];
            if (table.IsEmpty)
            {
                decoded.Clear();
                return decoded;
            }
            int pointerPosition = checked((int)index * pointerSize);
            int start = XcfReader.Offset(XcfReader.ReadPointer(table.Slice(pointerPosition, pointerSize)), tileDataStart, file.Length);
            ulong next = XcfReader.ReadPointer(table.Slice(pointerPosition + pointerSize, pointerSize));
            bool last = index + 2 == table.Length / pointerSize;
            int maximumLength = TilePixels * channels * 3 / 2;
            int length = last ? Math.Min(file.Length - start, maximumLength) : XcfReader.Offset(next, start + 1, file.Length) - start;
            if (length > maximumLength) { throw new InvalidDataException("XCF tile exceeds the format's encoded size limit."); }
            ReadOnlySpan<byte> input = file.Slice(start, length);
            int consumed;
            switch (compression)
            {
                case 0:
                    if (decodedLength > input.Length || !last && input.Length != decodedLength)
                    { throw new InvalidDataException("Invalid uncompressed XCF tile length."); }
                    return input[..decodedLength];
                case 1: consumed = ExpandRuns(input, decoded, channels); break;
                case 2: consumed = Inflate(input, decoded); break;
                default: throw new NotSupportedException($"XCF compression mode {compression} is not supported.");
            }
            if (!last && consumed != length) { throw new InvalidDataException("Unexpected data between XCF tiles."); }
            return decoded;
        }

        private static int ExpandRuns(ReadOnlySpan<byte> input, Span<byte> output, int channels)
        {
            XcfReader reader = new(input);
            int pixels = output.Length / channels;
            for (int channel = 0; channel < channels; channel++)
            {
                int pixel = 0;
                while (pixel < pixels)
                {
                    int code = reader.Take(1)[0];
                    bool literal = code >= 128;
                    int run = code switch
                    {
                        127 or 128 => BinaryPrimitives.ReadUInt16BigEndian(reader.Take(2)),
                        < 127 => code + 1,
                        _ => 256 - code
                    };
                    if (run <= 0 || run > pixels - pixel) { throw new InvalidDataException("Invalid XCF RLE channel run length."); }
                    int target = pixel * channels + channel;
                    if (literal)
                    {
                        ReadOnlySpan<byte> values = reader.Take(run);
                        foreach (byte value in values) { output[target] = value; target += channels; }
                    }
                    else
                    {
                        byte value = reader.Take(1)[0];
                        for (int i = 0; i < run; i++) { output[target] = value; target += channels; }
                    }
                    pixel += run;
                }
            }
            return input.Length - reader.Remaining;
        }

        private static int Inflate(ReadOnlySpan<byte> input, Span<byte> output)
        {
            using ZLibDecoder decoder = new();
            OperationStatus status = decoder.Decompress(input, output, out int consumed, out int written);
            if (status == OperationStatus.DestinationTooSmall && written == output.Length)
            {
                Span<byte> extra = stackalloc byte[1];
                status = decoder.Decompress(input[consumed..], extra, out int trailer, out int overflow);
                if (overflow != 0) { throw new InvalidDataException("XCF zlib tile expands past its declared dimensions."); }
                consumed += trailer;
            }
            if (status != OperationStatus.Done || written != output.Length) { throw new InvalidDataException("Invalid XCF zlib tile."); }
            return consumed;
        }
    }
}
