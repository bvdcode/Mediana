// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Images.Metadata
{
    internal readonly record struct PsdThumbnail(uint Width, uint Height, uint Stride,
        bool IsJpeg, bool IsBgr, ReadOnlyMemory<byte> Pixels)
    {
        internal static PsdThumbnail Read(ReadOnlyMemory<byte> payload, int resourceId)
        {
            ImageMetadataCursor cursor = new(payload);
            uint format = cursor.Dword(), width = cursor.Dword(), height = cursor.Dword(), stride = cursor.Dword();
            uint size = cursor.Dword(), compressed = cursor.Dword();
            int bits = cursor.Word(), planes = cursor.Word();
            if (width == 0 || height == 0 || bits != 24 || planes != 1 || format > 1
                || stride != ((ulong)width * 24 + 31) / 32 * 4 || size != (ulong)stride * height
                || compressed != cursor.Remaining || (format == 0 && compressed != size))
            { throw new InvalidDataException("Invalid PSD thumbnail declaration."); }
            return new(width, height, stride, format == 1, resourceId == PsdResourceReader.LegacyThumbnail, cursor.Take(compressed));
        }
    }
}
