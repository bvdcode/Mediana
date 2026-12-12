// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    internal readonly record struct HuffYuvTables(HuffYuvCodebook First, HuffYuvCodebook Second, HuffYuvCodebook Third)
    {
        internal static HuffYuvTables Read(HuffYuvConfiguration configuration)
        {
            ReadOnlySpan<byte> data = configuration.CodeLengths.Span;
            if (data.IsEmpty)
            {
                return configuration.CodedBits == 16 ? HuffYuvClassicTables.Yuv : HuffYuvClassicTables.Rgb;
            }
            int offset = 0;
            return new(HuffYuvCodebook.Read(data, ref offset), HuffYuvCodebook.Read(data, ref offset),
                HuffYuvCodebook.Read(data, ref offset));
        }
    }
}
