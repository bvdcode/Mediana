// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Codecs.Compression;

namespace Mediana.Documents.Pdf
{
    internal static class PdfCcittImage
    {
        internal static byte[] Decode(ReadOnlyMemory<byte> data, PdfValue image, PdfValue parameters, PdfStorage storage, CancellationToken token)
        {
            if (parameters.Kind is not (PdfValueKind.Dictionary or PdfValueKind.Null))
            { throw new InvalidDataException("PDF CCITT parameters must be a dictionary."); }

            if (Integer(parameters, "K", 0) >= 0 || Flag("EndOfLine") || Flag("EncodedByteAlign"))
            { throw new NotSupportedException("PDF CCITT images require unaligned Group 4 coding."); }

            int width = Integer(image, "Width", 0), height = Integer(image, "Height", 0);
            int columns = Integer(parameters, "Columns", 1728), rows = Integer(parameters, "Rows", 0);
            bool endOfBlock = Flag("EndOfBlock", true), blackIsOne = Flag("BlackIs1");
            if (width <= 0 || height <= 0 || columns != width || rows < 0 || (!endOfBlock && rows != 0 && rows != height))
            { throw new InvalidDataException("PDF CCITT dimensions do not match the image dictionary."); }

            PdfReaderOptions options = storage.Budget.Options;
            long size = ((width + 7L) / 8) * height, workspace = (width + 2L) * 2;
            if ((long)width * height > options.MaximumImagePixels || size > options.MaximumDecodedBytes
                || size + workspace * sizeof(int) > options.MaximumImageBytes)
            { throw new InvalidDataException("PDF CCITT image exceeds its pixel or byte limit."); }

            byte[] samples = new byte[(int)size];
            int[] changes = ArrayPool<int>.Shared.Rent((int)workspace);
            try
            {
                FaxDecoder.Decode(data.Span, samples, width, height, compression: 4, options: 0,
                    lowBitFirst: false, changes, token, requireGroup4EndOfBlock: endOfBlock);
            }
            finally { ArrayPool<int>.Shared.Return(changes); }

            if (!blackIsOne)
            {
                int stride = (int)((width + 7L) / 8);
                for (int row = 0; row < height; row++)
                {
                    token.ThrowIfCancellationRequested();
                    Span<byte> line = samples.AsSpan(row * stride, stride);
                    for (int i = 0; i < stride; i++) { line[i] ^= byte.MaxValue; }
                }
            }
            return samples;

            int Integer(PdfValue dictionary, string key, int defaultValue)
            {
                PdfValue value = storage.Resolve(dictionary.Get(key), token);
                return value.Kind == PdfValueKind.Null ? defaultValue : value.Integer();
            }

            bool Flag(string key, bool defaultValue = false)
            {
                PdfValue value = storage.Resolve(parameters.Get(key), token);
                return value.Kind switch
                {
                    PdfValueKind.Null => defaultValue,
                    PdfValueKind.Boolean => value.Number != 0,
                    _ => throw new InvalidDataException("PDF CCITT parameter " + key + " must be a boolean.")
                };
            }
        }
    }
}
