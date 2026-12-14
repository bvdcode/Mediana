// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Formats.Jpeg;

namespace Mediana.Streaming.Rtp
{
    internal static class RtpJpegScanHeader
    {
        private const int QuantizationCoefficients = 64;
        private static readonly byte[] huffmanSegments = CreateHuffmanSegments();

        public static int GetLength(RtpJpegFrameHeader frame, RtpJpegQuantization quantization) =>
            2 + 18 + (4 + quantization.TableCount + quantization.Tables.Length) + (frame.RestartInterval != 0 ? 6 : 0) + 19 +
            huffmanSegments.Length + 14;

        public static void Write(Span<byte> output, RtpJpegFrameHeader frame, RtpJpegQuantization tables)
        {
            output[0] = 255;
            output[1] = 216;
            ReadOnlySpan<byte> jfif = [74, 70, 73, 70, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0];
            jfif.CopyTo(Segment(ref output, 2, 224, jfif.Length));

            Span<byte> quantization = Segment(ref output, 0, 219, tables.Tables.Length + tables.TableCount);
            ReadOnlySpan<byte> source = tables.Tables;
            for (int table = 0; table < tables.TableCount; table++)
            {
                int precision = tables.Precision >> table & 1;
                int bytes = QuantizationCoefficients << precision;
                quantization[0] = (byte)((precision << 4) | table);
                source[..bytes].CopyTo(quantization[1..]);
                source = source[bytes..];
                quantization = quantization[(bytes + 1)..];
            }

            if (frame.RestartInterval != 0)
            {
                BinaryPrimitives.WriteUInt16BigEndian(Segment(ref output, 0, 221, 2), frame.RestartInterval);
            }

            Span<byte> picture = Segment(ref output, 0, tables.Precision == 0 ? (byte)192 : (byte)193, 15);
            picture[0] = 8;
            BinaryPrimitives.WriteUInt16BigEndian(picture[1..], (ushort)frame.Height);
            BinaryPrimitives.WriteUInt16BigEndian(picture[3..], (ushort)frame.Width);
            picture[5] = 3;
            picture[6] = 1;
            picture[7] = frame.Sampling;
            picture[8] = 0;
            byte chromaTable = (byte)(tables.TableCount - 1);
            picture[9] = 2;
            picture[10] = 17;
            picture[11] = chromaTable;
            picture[12] = 3;
            picture[13] = 17;
            picture[14] = chromaTable;

            huffmanSegments.CopyTo(output);
            output = output[huffmanSegments.Length..];
            ReadOnlySpan<byte> scan = [3, 1, 0, 2, 17, 3, 17, 0, 63, 0];
            scan.CopyTo(Segment(ref output, 0, 218, scan.Length));
        }

        private static byte[] CreateHuffmanSegments()
        {
            const int markerAndTableHeader = 4 + 1 + 16;
            byte[] data = new byte[4 * markerAndTableHeader + 2 * JpegStandardTables.DcSymbols.Length +
                JpegStandardTables.LumaAcSymbols.Length + JpegStandardTables.ChromaAcSymbols.Length];
            Span<byte> destination = data;
            WriteHuffman(ref destination, 0, JpegStandardTables.LumaDcCounts, JpegStandardTables.DcSymbols);
            WriteHuffman(ref destination, 16, JpegStandardTables.LumaAcCounts, JpegStandardTables.LumaAcSymbols);
            WriteHuffman(ref destination, 1, JpegStandardTables.ChromaDcCounts, JpegStandardTables.DcSymbols);
            WriteHuffman(ref destination, 17, JpegStandardTables.ChromaAcCounts, JpegStandardTables.ChromaAcSymbols);
            return data;
        }

        private static void WriteHuffman(ref Span<byte> output, byte id, ReadOnlySpan<byte> counts, ReadOnlySpan<byte> values)
        {
            Span<byte> segment = Segment(ref output, 0, 196, 1 + counts.Length + values.Length);
            segment[0] = id;
            counts.CopyTo(segment[1..]);
            values.CopyTo(segment[(1 + counts.Length)..]);
        }

        private static Span<byte> Segment(ref Span<byte> output, int prefix, byte marker, int payloadLength)
        {
            output[prefix] = 255;
            output[prefix + 1] = marker;
            BinaryPrimitives.WriteUInt16BigEndian(output[(prefix + 2)..], checked((ushort)(payloadLength + 2)));
            Span<byte> data = output.Slice(prefix + 4, payloadLength);
            output = output[(prefix + 4 + payloadLength)..];
            return data;
        }
    }
}
