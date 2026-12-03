// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Compound;
using Mediana.Documents.OfficeArt;
using Mediana.Documents.OpenXml;
using System.Globalization;
using static Mediana.Documents.Word.BinaryWordData;

namespace Mediana.Documents.Word
{
    internal class BinaryWordPictures(CompoundFile file, WordReaderOptions options, CancellationToken token) : IDisposable
    {
        private const int PictureHeaderLength = 68;
        private readonly Dictionary<int, BinaryWordPictureData> _pictures = [];
        private Stream? _source;
        private long _read;

        internal WordInline Read(ReadOnlySpan<byte> properties, ReadOnlySpan<byte> additional, WordRunFormat format)
        {
            int offset = -1;
            bool dataMarker = false;
            Location(properties, ref offset, ref dataMarker);
            Location(additional, ref offset, ref dataMarker);
            if (dataMarker) { throw new NotSupportedException("Binary Word object placeholders are not supported."); }
            if (offset < 0) { throw new InvalidDataException("Binary Word inline image has no Data-stream position."); }
            if (!_pictures.TryGetValue(offset, out BinaryWordPictureData? picture))
            {
                picture = ReadPicture(offset);
                _pictures.Add(offset, picture);
            }
            if (picture.Unsupported is string reason)
            { return new WordDrawing(picture.Width, picture.Height, [new WordUnsupportedPaint(reason)], format); }
            string name = "doc-image-" + offset.ToString(CultureInfo.InvariantCulture) + "." + picture.Format;
            return new WordPicture(name, picture.Bytes, picture.Width, picture.Height, format, picture.Crop);
        }

        private BinaryWordPictureData ReadPicture(int offset)
        {
            token.ThrowIfCancellationRequested();
            if (_pictures.Count >= options.Package.MaximumParts) { throw new InvalidDataException("Binary Word exceeds its inline picture limit."); }
            Stream source = _source ??= file.OpenStream("Data", token);
            if (offset > source.Length - PictureHeaderLength) { throw new InvalidDataException("Truncated binary Word picture header."); }
            source.Position = offset;
            Span<byte> header = stackalloc byte[PictureHeaderLength];
            source.ReadExactly(header);
            int length = I32(header, 0), kind = U16(header, 6);
            if (length < PictureHeaderLength || length > source.Length - offset || U16(header, 4) != PictureHeaderLength)
            { throw new InvalidDataException("Invalid binary Word picture size."); }
            if (kind != 0x64) { throw new NotSupportedException("Binary Word picture does not contain an embedded shape."); }
            if (length > options.Package.MaximumPartBytes || length > options.Package.MaximumUncompressedBytes - _read)
            { throw new InvalidDataException("Binary Word inline pictures exceed the embedded image byte limit."); }
            _read += length;
            double width = WordFormatReader.Positive(I16(header, 28) * U16(header, 32) / 20_000d);
            double height = WordFormatReader.Positive(I16(header, 30) * U16(header, 34) / 20_000d);
            byte[] body = new byte[length - PictureHeaderLength];
            for (int position = 0; position < body.Length;)
            {
                token.ThrowIfCancellationRequested();
                int size = Math.Min(64 * 1024, body.Length - position);
                source.ReadExactly(body.AsSpan(position, size));
                position += size;
            }
            int next = 0;
            OfficeArtRecord shape = OfficeArtRecord.Read(body, ref next);
            if ((shape.Type, shape.Version) != (0xf004, 15))
            { throw new InvalidDataException("Invalid binary Word inline OfficeArt shape."); }
            if (next == body.Length)
            { return new("", default, width, height, default, "The page contains an unsupported inline OfficeArt shape."); }
            OpenXmlRelativeRectangle crop = Crop(shape.Data);
            OfficeArtRecord blip = OfficeArtPicture.Resolve(OfficeArtRecord.Read(body, ref next));
            return OfficeArtPicture.Raster(blip) is { } picture
                ? new(picture.Format, picture.Bytes, width, height, crop)
                : new("", default, width, height, crop, $"The page contains an unsupported OfficeArt picture type 0x{blip.Type:X4}.");
        }

        internal static OpenXmlRelativeRectangle Crop(ReadOnlyMemory<byte> shape)
        {
            double left = 0, top = 0, right = 0, bottom = 0;
            for (int position = 0; position < shape.Length;)
            {
                OfficeArtRecord value = OfficeArtRecord.Read(shape, ref position);
                if (value.Type != 0xf00b) { continue; }
                ReadOnlySpan<byte> entries = Slice(value.Data.Span, 0, value.Instance * 6);
                for (int i = 0; i < value.Instance; i++)
                {
                    switch (U16(entries, i * 6))
                    {
                        case 0x100: top = I32(entries, i * 6 + 2) / 65_536d; break;
                        case 0x101: bottom = I32(entries, i * 6 + 2) / 65_536d; break;
                        case 0x102: left = I32(entries, i * 6 + 2) / 65_536d; break;
                        case 0x103: right = I32(entries, i * 6 + 2) / 65_536d; break;
                    }
                }
            }
            if (left + right >= 1 || top + bottom >= 1)
            { throw new InvalidDataException("Binary Word picture crop leaves no visible image."); }
            return new(left, top, right, bottom);
        }

        private static void Location(ReadOnlySpan<byte> properties, ref int offset, ref bool data)
        {
            BinaryWordModifier sprm = new(properties);
            while (sprm.MoveNext())
            {
                switch (sprm.Code)
                {
                    case 0x6a03: offset = sprm.Integer; break;
                    case 0x0806: data = sprm.Byte != 0; break;
                }
            }
        }

        public void Dispose() => _source?.Dispose();
    }
}
