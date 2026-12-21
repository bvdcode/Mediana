// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Containers.Mp4
{
    internal readonly record struct Mp4FileBox(string Type, long Size, int HeaderSize)
    {
        public static async ValueTask<Mp4FileBox> ReadAsync(IRandomAccessByteSource source, long offset, long length,
            Memory<byte> header, CancellationToken token)
        {
            if (length - offset < 8)
            {
                throw new InvalidDataException("The final MP4 box header is truncated.");
            }
            await source.ReadRequiredAtAsync(offset, header[..8], token).ConfigureAwait(false);
            uint shortSize = Mp4Binary.UInt32(header.Span, 0);
            string type = Mp4Binary.FourCc(header.Span, 4);
            int headerSize = 8;
            long size;
            if (shortSize == 1)
            {
                if (length - offset < 16)
                {
                    throw new InvalidDataException("The extended MP4 box header is truncated.");
                }
                await source.ReadRequiredAtAsync(offset + 8, header.Slice(8, 8), token).ConfigureAwait(false);
                size = Mp4Binary.Offset64(Mp4Binary.UInt64(header.Span, 8));
                headerSize = 16;
            }
            else
            {
                size = shortSize == 0 ? length - offset : shortSize;
            }
            if (type == "uuid")
            {
                headerSize += 16;
            }
            if (size < headerSize || size > length - offset)
            {
                throw new InvalidDataException($"Invalid MP4 '{Mp4Binary.FormatFourCc(type)}' box at offset {offset}.");
            }
            return new(type, size, headerSize);
        }
    }
}
