// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Entropy;
using Mediana.Core.Video;

namespace Mediana.Codecs.UtVideo
{
    internal static class UtVideoPlaneDecoder
    {
        internal static void Decode(ReadOnlySpan<byte> input, Span<byte> output, PlaneLayout layout, Span<short> table,
            int bands, int rowGroup, int predictorRows, UtVideoPrediction prediction, CancellationToken cancellationToken)
        {
            const int codeLengths = ByteHuffmanTable.SymbolCount;
            int encodedConstant = UtVideoHuffman.Build(input[..codeLengths], table);
            Span<int> pairs = stackalloc int[ByteHuffmanTable.PrefixLength];
            if (encodedConstant < 0)
            {
                ByteHuffmanPairs.Build(table, pairs);
            }
            ReadOnlySpan<byte> offsets = input.Slice(codeLengths, bands * sizeof(uint));
            ReadOnlySpan<byte> payload = input[(codeLengths + offsets.Length)..];
            int firstRow = 0;
            int firstByte = 0;
            int rows = layout.Height / rowGroup;
            int columns = layout.RowBytes * predictorRows;
            for (int band = 1; band <= bands; band++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int lastRow = (int)((long)rows * band / bands) * rowGroup;
                int lastByte = (int)BinaryPrimitives.ReadUInt32LittleEndian(offsets[((band - 1) * sizeof(uint))..]);
                Span<byte> residuals = output.Slice(firstRow * layout.RowBytes, (lastRow - firstRow) * layout.RowBytes);
                ReadOnlySpan<byte> coded = payload[firstByte..lastByte];
                if (residuals.IsEmpty || encodedConstant >= 0)
                {
                    if (!coded.IsEmpty)
                    {
                        throw new InvalidDataException("An Ut Video band has unexpected coded data.");
                    }
                    residuals.Fill((byte)encodedConstant);
                }
                else
                {
                    DecodeResiduals(coded, residuals, columns, table, pairs, cancellationToken);
                }
                if (!residuals.IsEmpty)
                {
                    UtVideoPlanePredictor.Restore(residuals, columns, prediction);
                }
                firstRow = lastRow;
                firstByte = lastByte;
            }
        }

        private static void DecodeResiduals(ReadOnlySpan<byte> coded, Span<byte> residuals, int columns,
            ReadOnlySpan<short> table, ReadOnlySpan<int> pairs, CancellationToken cancellationToken)
        {
            if ((long)coded.Length * 8 < residuals.Length)
            {
                throw new InvalidDataException("An Ut Video band has too few coded bits.");
            }
            WordSwappedBitReader reader = new(coded);
            for (int row = 0; row < residuals.Length; row += columns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ByteHuffmanPairs.Decode(ref reader, table, pairs, residuals.Slice(row, columns));
            }
            if ((long)reader.BytesRemaining * 8 + reader.BufferedBits > 32)
            {
                throw new InvalidDataException("An Ut Video band has unexpected trailing codewords.");
            }
        }
    }
}
