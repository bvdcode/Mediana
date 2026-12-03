// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.OfficeArt
{
    internal static class OfficeArtPicture
    {
        internal static (string Format, ReadOnlyMemory<byte> Bytes) Embedded(OfficeArtRecord record)
        {
            if (record.Type == 0xf007)
            {
                const int storeHeader = 36;
                if (record.Data.Length < storeHeader) { throw new InvalidDataException("Truncated OfficeArt picture store entry."); }
                int position = storeHeader + record.Data.Span[33];
                if (position == record.Data.Length) { throw new NotSupportedException("Delayed OfficeArt pictures are not supported."); }
                record = OfficeArtRecord.Read(record.Data, ref position);
            }
            if (record.Version != 0) { throw new InvalidDataException("Invalid OfficeArt picture version."); }
            (string format, int uidCount) = (record.Type, record.Instance) switch
            {
                (0xf01d, 0x46a or 0x6e2) => ("jpg", 1),
                (0xf01d, 0x46b or 0x6e3) => ("jpg", 2),
                (0xf01e, 0x6e0) => ("png", 1),
                (0xf01e, 0x6e1) => ("png", 2),
                _ => throw new NotSupportedException($"Unsupported OfficeArt picture type 0x{record.Type:X4}.")
            };
            int imageOffset = uidCount * 16 + 1;
            if (imageOffset >= record.Data.Length) { throw new InvalidDataException("OfficeArt picture data is missing."); }
            return (format, record.Data[imageOffset..]);
        }
    }
}
