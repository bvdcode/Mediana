// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Text;

namespace Mediana.Streaming.Http
{
    internal struct MultipartHeaders
    {
        public int? Length { get; private set; }
        public bool? Jpeg { get; private set; }

        public void Add(ReadOnlySpan<byte> line, int maxFrameBytes)
        {
            int colon = line.IndexOf((byte)':');
            if (colon <= 0) { throw new InvalidDataException("Malformed multipart header field."); }
            ReadOnlySpan<byte> value = line[(colon + 1)..].Trim(" \t"u8);
            if (Ascii.EqualsIgnoreCase(line[..colon], "Content-Length"u8))
            {
                if (Length is not null || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int length)
                    || length < 0 || length > maxFrameBytes)
                {
                    throw new InvalidDataException("Invalid, duplicate or excessive multipart Content-Length.");
                }
                Length = length;
            }
            else if (Ascii.EqualsIgnoreCase(line[..colon], "Content-Type"u8))
            {
                if (Jpeg.HasValue) { throw new InvalidDataException("Duplicate multipart Content-Type."); }
                int semi = value.IndexOf((byte)';');
                if (semi >= 0) { value = value[..semi].TrimEnd(" \t"u8); }
                Jpeg = Ascii.EqualsIgnoreCase(value, "image/jpeg"u8);
            }
            else if (Ascii.EqualsIgnoreCase(line[..colon], "Content-Transfer-Encoding"u8) &&
                !Ascii.EqualsIgnoreCase(value, "binary"u8) && !Ascii.EqualsIgnoreCase(value, "8bit"u8))
            {
                throw new NotSupportedException("Motion JPEG requires binary multipart bodies.");
            }
        }
    }
}
