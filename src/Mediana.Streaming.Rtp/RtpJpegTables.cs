// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Formats.Jpeg;

namespace Mediana.Streaming.Rtp
{
    internal ref struct RtpJpegTables(Span<Range> tableRanges, Span<byte> tableKinds)
    {
        private const byte Luminance = 1;
        private const byte Chrominance = 2;
        private const int AcOffset = 4;
        private readonly Span<Range> quantizers = tableRanges;
        private readonly Span<byte> huffman = tableKinds;
        private bool explicitHuffman;

        public void ReadQuantizers(ReadOnlySpan<byte> segment, int end)
        {
            if (segment.IsEmpty)
            {
                throw new InvalidDataException("Empty JPEG quantization segment.");
            }
            while (!segment.IsEmpty)
            {
                int index = segment[0] & 15;
                int precision = segment[0] >> 4;
                int size = 64 << precision;
                if (index > 3 || precision > 1 || segment.Length <= size)
                {
                    throw new InvalidDataException("Invalid JPEG quantization table.");
                }
                ReadOnlySpan<byte> values = segment.Slice(1, size);
                if (precision == 0 ? values.Contains((byte)0) : MemoryMarshal.Cast<byte, ushort>(values).Contains((ushort)0))
                {
                    throw new InvalidDataException("A JPEG quantization coefficient is zero.");
                }
                int start = end - segment.Length + 1;
                quantizers[index] = start..(start + size);
                segment = segment[(1 + size)..];
            }
        }

        public readonly Range Quantizer(int index)
        {
            if (index > 3 || quantizers[index].End.Value == 0)
            {
                throw new InvalidDataException("The JPEG component references a missing quantization table.");
            }
            return quantizers[index];
        }

        public void ReadHuffman(ReadOnlySpan<byte> segment)
        {
            if (segment.IsEmpty)
            {
                throw new InvalidDataException("Empty JPEG Huffman segment.");
            }
            explicitHuffman = true;
            while (!segment.IsEmpty)
            {
                if (segment.Length < 17 || (segment[0] >> 4) > 1 || (segment[0] & 15) > 3)
                {
                    throw new InvalidDataException("Invalid JPEG Huffman table header.");
                }
                int index = segment[0] & 3;
                bool ac = (segment[0] & 16) != 0;
                ReadOnlySpan<byte> counts = segment.Slice(1, 16);
                Vector128<byte> lengths = MemoryMarshal.Read<Vector128<byte>>(counts);
                int length = Vector128.Sum(Vector128.WidenLower(lengths) + Vector128.WidenUpper(lengths));
                if (length is 0 or > 256 || segment.Length - 17 < length)
                {
                    throw new InvalidDataException("Invalid JPEG Huffman table length.");
                }
                ReadOnlySpan<byte> symbols = segment.Slice(17, length);
                huffman[index + (ac ? AcOffset : 0)] = Identify(ac, counts, symbols);
                segment = segment[(17 + length)..];
            }
        }

        private static byte Identify(bool ac, ReadOnlySpan<byte> counts, ReadOnlySpan<byte> symbols)
        {
            if (ac)
            {
                if (counts.SequenceEqual(JpegStandardTables.LumaAcCounts) && symbols.SequenceEqual(JpegStandardTables.LumaAcSymbols))
                {
                    return Luminance;
                }
                if (counts.SequenceEqual(JpegStandardTables.ChromaAcCounts) && symbols.SequenceEqual(JpegStandardTables.ChromaAcSymbols))
                {
                    return Chrominance;
                }
            }
            else if (symbols.SequenceEqual(JpegStandardTables.DcSymbols))
            {
                if (counts.SequenceEqual(JpegStandardTables.LumaDcCounts))
                {
                    return Luminance;
                }
                if (counts.SequenceEqual(JpegStandardTables.ChromaDcCounts))
                {
                    return Chrominance;
                }
            }
            return 0;
        }

        public readonly void ValidateScan(ReadOnlySpan<byte> frame, ReadOnlySpan<byte> scan)
        {
            if (scan.Length != 10 || scan[0] != 3 || scan[7] != 0 || scan[8] != 63 || scan[9] != 0)
            {
                throw new NotSupportedException("RTP/JPEG requires one interleaved sequential scan.");
            }
            for (int i = 0; i < 3; i++)
            {
                if (scan[1 + 2 * i] != frame[6 + 3 * i])
                {
                    throw new NotSupportedException("RTP/JPEG requires Y, Cb and Cr in frame order.");
                }
                byte selectors = scan[2 + 2 * i];
                // Abbreviated Motion JPEG omits the standard tables.
                if (!explicitHuffman && selectors == (i == 0 ? 0 : 0x11))
                {
                    continue;
                }
                int dc = selectors >> 4;
                int ac = selectors & 15;
                byte expected = i == 0 ? Luminance : Chrominance;
                if (dc > 3 || ac > 3 || huffman[dc] != expected || huffman[AcOffset + ac] != expected)
                {
                    throw new NotSupportedException("RTP/JPEG requires the standard JPEG Huffman tables.");
                }
            }
        }
    }
}
