// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;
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

        internal void ReadPictureTables(ref WordSwappedBitReader reader)
        {
            First.ReadPictureTable(ref reader);
            Second.ReadPictureTable(ref reader);
            Third.ReadPictureTable(ref reader);
        }
    }
}
