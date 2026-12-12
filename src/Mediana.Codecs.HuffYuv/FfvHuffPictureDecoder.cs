// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Codecs.Entropy;
using Mediana.Codecs.Transforms;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    internal class FfvHuffPictureDecoder
    {
        private readonly FfvHuffConfiguration configuration;
        private readonly MediaBufferAllocator allocator;
        private readonly FfvHuffCodebook[] tables;
        private readonly VideoFormat format;
        private readonly PlaneLayout[] layout;
        private readonly int bufferBytes;
        private readonly int sampleCount;
        private readonly int symbolCount;

        internal FfvHuffPictureDecoder(EncodedStreamInfo stream, FfvHuffConfiguration configuration, MediaBufferAllocator allocator)
        {
            this.configuration = configuration;
            this.allocator = allocator;
            VideoColorInfo? color = configuration.PixelFormat is PlanarVideoPixelFormat { ColorModel: PlanarColorModel.Gbr }
                ? new(ColorPrimaries.Unspecified, TransferFunction.Unspecified, MatrixCoefficients.Rgb, ColorRange.Full,
                    ChromaLocation.Unspecified) : null;
            format = new(configuration.Width, configuration.Height, configuration.PixelFormat, color,
                stream.AspectRatioDescription?.Value, stream.ColorDescription);
            layout = format.CreateTightLayout();
            bufferBytes = checked(layout[^1].Offset + layout[^1].Stride * layout[^1].Height);
            sampleCount = bufferBytes / (configuration.Precision == 8 ? 1 : sizeof(ushort));
            symbolCount = 1 << Math.Min(configuration.Precision, 14);
            Span<byte> lengths = stackalloc byte[symbolCount];
            tables = new FfvHuffCodebook[layout.Length];
            int offset = 0;
            for (int plane = 0; plane < tables.Length; plane++)
            {
                FfvHuffCodebook table = new(symbolCount);
                HuffYuvLengths.Read(configuration.CodeLengths.Span, lengths, ref offset);
                table.Build(lengths);
                tables[plane] = table;
            }
        }

        internal VideoFrame Decode(MediaPacket packet, CancellationToken token)
        {
            ReadOnlySpan<byte> bytes = packet.Data.Span;
            if (!HuffYuvRandomAccessInspector.IsCompleteWordPacket(bytes.Length))
            {
                throw new InvalidDataException("An FFVHUFF packet requires full 32-bit words.");
            }
            WordSwappedBitReader bits = new(bytes);
            if (configuration.PictureTables)
            {
                ReadPictureTables(ref bits, token);
            }
            int bitsPerSample = configuration.Precision == 16 ? 3 : 1;
            if ((long)sampleCount * bitsPerSample > (long)bits.BytesRemaining * 8 + bits.BufferedBits)
            {
                throw new InvalidDataException("The FFVHUFF packet has too few bits for the coded picture.");
            }

            using WritableMediaBuffer pixels = allocator.Allocate(bufferBytes);
            for (int plane = 0; plane < tables.Length; plane++)
            {
                PlaneLayout target = layout[plane];
                Span<byte> planeBytes = pixels.Span.Slice(target.Offset, target.Stride * target.Height);
                if (configuration.Precision == 8)
                {
                    DecodePlane(ref bits, planeBytes, target.Stride, tables[plane], token);
                }
                else
                {
                    DecodePlane(ref bits, MemoryMarshal.Cast<byte, ushort>(planeBytes),
                        target.Stride / sizeof(ushort), tables[plane], token);
                }
            }
            using MediaBuffer buffer = pixels.Publish();
            return new(format, buffer, layout, packet.PresentationTime ?? packet.DecodeTime, packet.Duration);
        }

        private void ReadPictureTables(ref WordSwappedBitReader bits, CancellationToken token)
        {
            Span<byte> lengths = stackalloc byte[symbolCount];
            foreach (FfvHuffCodebook table in tables)
            {
                token.ThrowIfCancellationRequested();
                HuffYuvLengths.Read(ref bits, lengths);
                table.Build(lengths);
            }
        }

        private void DecodePlane<T>(ref WordSwappedBitReader bits, scoped Span<T> plane, int width, FfvHuffCodebook table,
            CancellationToken token) where T : unmanaged, IBinaryInteger<T>
        {
            int mask = (1 << configuration.Precision) - 1;
            bool extraBits = configuration.Precision == 16;
            HuffYuvPredictor predictor = configuration.Predictor;
            int fieldStride = configuration.FieldStride * width;
            int previous = 0;
            int diagonal = 0;
            for (int offset = 0; offset < plane.Length; offset += width)
            {
                token.ThrowIfCancellationRequested();
                Span<T> row = plane.Slice(offset, width);
                if (offset < fieldStride || predictor == HuffYuvPredictor.Left)
                {
                    previous = DecodeLeft(ref bits, row, table, extraBits, previous, mask);
                    continue;
                }
                ReadOnlySpan<T> above = plane.Slice(offset - fieldStride, width);
                if (predictor == HuffYuvPredictor.Gradient)
                {
                    previous = DecodeGradient(ref bits, row, above, table, extraBits, previous, mask);
                }
                else
                {
                    if (offset == fieldStride)
                    {
                        diagonal = (byte)int.CreateTruncating(plane[0]);
                    }
                    previous = DecodeMedian(ref bits, row, above, table, extraBits, previous, mask, ref diagonal);
                }
            }
        }

        private static int DecodeLeft<T>(ref WordSwappedBitReader bits, scoped Span<T> row, FfvHuffCodebook table,
            bool extraBits, int previous, int mask) where T : unmanaged, IBinaryInteger<T>
        {
            for (int x = 0; x < row.Length; x++)
            {
                previous = (ReadResidual(ref bits, table, extraBits) + previous) & mask;
                row[x] = T.CreateTruncating(previous);
            }
            return previous;
        }

        private static int DecodeGradient<T>(ref WordSwappedBitReader bits, scoped Span<T> row,
            scoped ReadOnlySpan<T> above, FfvHuffCodebook table, bool extraBits, int previous, int mask)
            where T : unmanaged, IBinaryInteger<T>
        {
            for (int x = 0; x < row.Length; x++)
            {
                previous = (ReadResidual(ref bits, table, extraBits) + previous) & mask;
                row[x] = T.CreateTruncating((previous + int.CreateTruncating(above[x])) & mask);
            }
            return previous;
        }

        private static int DecodeMedian<T>(ref WordSwappedBitReader bits, scoped Span<T> row, scoped ReadOnlySpan<T> above,
            FfvHuffCodebook table, bool extraBits, int previous, int mask, ref int diagonal)
            where T : unmanaged, IBinaryInteger<T>
        {
            int previousTop = diagonal;
            for (int x = 0; x < row.Length; x++)
            {
                int residual = ReadResidual(ref bits, table, extraBits);
                int top = int.CreateTruncating(above[x]);
                int gradient = (previous + top - previousTop) & mask;
                int prediction = ByteMedianPredictor.Select(previous, top, gradient);
                previous = (residual + prediction) & mask;
                row[x] = T.CreateTruncating(previous);
                previousTop = top;
            }
            diagonal = previousTop;
            return previous;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ReadResidual(ref WordSwappedBitReader bits, FfvHuffCodebook table, bool extraBits)
        {
            int residual = table.Decode(ref bits);
            return extraBits ? (residual << 2) | (int)bits.Read(2) : residual;
        }
    }
}
