// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Documents.OpenXml
{
    internal static class OfficeZipMediaType
    {
        internal const int ProbeLength = 96;
        internal static ReadOnlySpan<byte> OpenDocument(ReadOnlySpan<byte> prefix)
        {
            const int mediaOffset = 38;
            if (prefix.Length < mediaOffset || !OpenXmlPackage.HasZipSignature(prefix)) { return default; }
            int flags = BinaryPrimitives.ReadUInt16LittleEndian(prefix[6..]);
            if ((flags & 9) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(prefix[8..]) != 0
                || !prefix.Slice(26, 12).SequenceEqual("\x08\0\0\0mimetype"u8)) { return default; }
            int size = BinaryPrimitives.ReadInt32LittleEndian(prefix[18..]);
            if (size < 0 || size > prefix.Length - mediaOffset || size != BinaryPrimitives.ReadInt32LittleEndian(prefix[22..]))
            { return default; }
            ReadOnlySpan<byte> mime = prefix.Slice(mediaOffset, size);
            return mime.StartsWith("application/vnd.oasis.opendocument."u8) ? mime : default;
        }
    }
}
