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
                    DecodeResiduals(coded, residuals, columns, table, cancellationToken);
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
            ReadOnlySpan<short> table, CancellationToken cancellationToken)
        {
            if ((long)coded.Length * 8 < residuals.Length)
            {
                throw new InvalidDataException("An Ut Video band has too few coded bits.");
            }
            WordSwappedBitReader reader = new(coded);
            for (int row = 0; row < residuals.Length; row += columns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Span<byte> line = residuals.Slice(row, columns);
                for (int x = 0; x < line.Length; x++)
                {
                    line[x] = ByteHuffmanTable.Decode(ref reader, table);
                }
            }
            if ((long)reader.BytesRemaining * 8 + reader.BufferedBits > 32)
            {
                throw new InvalidDataException("An Ut Video band has unexpected trailing codewords.");
            }
        }
    }
}
