// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Images.Xcf
{
    internal readonly ref struct XcfDocument
    {
        private readonly ReadOnlySpan<byte> layerPointers;
        private readonly int layerDataStart;

        public XcfDocument(ReadOnlySpan<byte> data, CancellationToken token)
        {
            XcfReader reader = new(data);
            if (!reader.Take(9).SequenceEqual("gimp xcf "u8)) { throw new InvalidDataException("Invalid XCF signature."); }
            Version = ReadVersion(reader.Take(5));
            Data = data;
            PointerSize = Version >= 11 ? 8 : 4;
            Width = reader.ReadDimension();
            Height = reader.ReadDimension();
            ColorModel = reader.ReadUInt32();
            if (ColorModel > 2) { throw new InvalidDataException("Invalid XCF image color model."); }
            Precision = Version >= 4 ? reader.ReadUInt32() : 150;
            uint compression = 0;
            ReadOnlySpan<byte> palette = default;
            ReadOnlySpan<byte> profile = default;
            while (reader.ReadProperty(out uint property, out ReadOnlySpan<byte> payload))
            {
                token.ThrowIfCancellationRequested();
                switch ((XcfProperty)property)
                {
                    case XcfProperty.ColorMap when ColorModel == 2:
                        if (Version == 0) { throw new NotSupportedException("XCF version 0 indexed colors are not supported."); }
                        palette = ReadPalette(payload);
                        break;
                    case XcfProperty.Compression:
                        if (payload.Length != 1) { throw new InvalidDataException("Invalid XCF compression property."); }
                        compression = payload[0];
                        break;
                    case XcfProperty.Parasites:
                        ReadOnlySpan<byte> found = ReadProfile(payload, token);
                        if (!found.IsEmpty) { profile = found; }
                        break;
                }
            }
            Palette = palette;
            Compression = compression;
            Profile = profile;
            int tableStart = data.Length - reader.Remaining;
            while (reader.ReadPointer(PointerSize) != 0) { token.ThrowIfCancellationRequested(); }
            int tableEnd = data.Length - reader.Remaining - PointerSize;
            layerPointers = data[tableStart..tableEnd];
            layerDataStart = tableEnd + PointerSize;
            if (ColorModel == 2 && Palette.IsEmpty) { throw new InvalidDataException("Indexed XCF is missing its palette."); }
        }

        public int Version { get; }
        public int PointerSize { get; }
        public int Width { get; }
        public int Height { get; }
        public uint ColorModel { get; }
        public uint Precision { get; }
        public uint Compression { get; }
        public ReadOnlySpan<byte> Data { get; }
        public ReadOnlySpan<byte> Palette { get; }
        public ReadOnlySpan<byte> Profile { get; }
        public int LayerCount => layerPointers.Length / PointerSize;
        public bool LinearSamples => Precision == 100 && ColorModel != 2;

        public int GetLayerOffset(int index)
        {
            ulong pointer = XcfReader.ReadPointer(layerPointers.Slice(index * PointerSize, PointerSize));
            return XcfReader.Offset(pointer, layerDataStart, Data.Length);
        }

        private static int ReadVersion(ReadOnlySpan<byte> bytes)
        {
            if (bytes.SequenceEqual("file\0"u8)) { return 0; }
            if (bytes[0] != 'v' || bytes[4] != 0 || bytes[1] is < (byte)'0' or > (byte)'9' ||
                bytes[2] is < (byte)'0' or > (byte)'9' || bytes[3] is < (byte)'0' or > (byte)'9')
            {
                throw new InvalidDataException("Invalid XCF version tag.");
            }
            return (bytes[1] - '0') * 100 + (bytes[2] - '0') * 10 + bytes[3] - '0';
        }

        private static ReadOnlySpan<byte> ReadPalette(ReadOnlySpan<byte> payload)
        {
            XcfReader reader = new(payload);
            uint colors = reader.ReadUInt32();
            if (colors is 0 or > 256 || reader.Remaining != colors * 3) { throw new InvalidDataException("Invalid XCF palette."); }
            return payload[4..];
        }

        private static ReadOnlySpan<byte> ReadProfile(ReadOnlySpan<byte> payload, CancellationToken token)
        {
            XcfReader reader = new(payload);
            ReadOnlySpan<byte> result = default;
            while (reader.Remaining > 0)
            {
                token.ThrowIfCancellationRequested();
                bool profile = reader.ReadString().SequenceEqual("icc-profile"u8);
                reader.ReadUInt32();
                ReadOnlySpan<byte> data = reader.TakeBlock();
                if (profile) { result = data; }
            }
            return result;
        }
    }
}
