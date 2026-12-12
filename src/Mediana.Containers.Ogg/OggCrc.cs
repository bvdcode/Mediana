// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats;

namespace Mediana.Containers.Ogg
{
    internal static class OggCrc
    {
        public static uint Compute(ReadOnlySpan<byte> page)
        {
            uint crc = NonReflectedIeeeCrc32.Append(0, page[..OggPage.ChecksumOffset]);
            crc = NonReflectedIeeeCrc32.Append(crc, [0, 0, 0, 0]);
            return NonReflectedIeeeCrc32.Append(crc, page[(OggPage.ChecksumOffset + sizeof(uint))..]);
        }
    }
}
