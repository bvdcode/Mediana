// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Formats.Jpeg;

namespace Mediana.Streaming.Rtp
{
    internal readonly ref struct RtpJpegSource
    {
        public RtpJpegFrameHeader Header { get; }
        public ReadOnlySpan<byte> Luma { get; }
        public ReadOnlySpan<byte> Chroma { get; }
        private readonly ReadOnlySpan<byte> scanWithEndMarker;
        public int ScanLength => scanWithEndMarker.Length - 2;

        public void CopyScan(int offset, Span<byte> output) =>
            RtpJpegFragment.Copy(scanWithEndMarker.Slice(offset, output.Length + 1), output);

        public RtpJpegSource(ReadOnlySpan<byte> picture)
        {
            int position = 0;
            if (JpegMarkers.ReadMarker(picture, ref position) != 0xd8)
            {
                throw new InvalidDataException("The Motion JPEG picture has no SOI.");
            }
            Span<Range> quantizers = stackalloc Range[4];
            Span<byte> huffman = stackalloc byte[8];
            quantizers.Clear();
            huffman.Clear();
            RtpJpegTables tables = new(quantizers, huffman);
            ReadOnlySpan<byte> frame = default;
            int width = 0;
            int height = 0;
            ushort restart = 0;
            while (true)
            {
                byte marker = JpegMarkers.ReadMarker(picture, ref position);
                if (marker is >= 0xd0 and <= 0xd9 or 1)
                {
                    throw new InvalidDataException("Unexpected standalone JPEG marker before the scan.");
                }
                ReadOnlySpan<byte> segment = JpegMarkers.ReadSegment(picture, ref position);
                switch (marker)
                {
                    case 0xc0 or 0xc1:
                        if (!frame.IsEmpty)
                        {
                            throw new InvalidDataException("Multiple JPEG frame headers precede the scan.");
                        }
                        (width, height) = ReadDimensions(segment);
                        frame = segment;
                        break;
                    case 0xc4:
                        tables.ReadHuffman(segment);
                        break;
                    case 0xdb:
                        tables.ReadQuantizers(segment, position);
                        break;
                    case 0xdd:
                        if (segment.Length != 2)
                        {
                            throw new InvalidDataException("Invalid JPEG restart interval segment.");
                        }
                        restart = BinaryPrimitives.ReadUInt16BigEndian(segment);
                        break;
                    case 0xda:
                        if (frame.IsEmpty)
                        {
                            throw new InvalidDataException("The JPEG scan has no frame header.");
                        }
                        tables.ValidateScan(frame, segment);
                        Luma = picture[tables.Quantizer(frame[8])];
                        Chroma = picture[tables.Quantizer(frame[11])];
                        if (frame[11] != frame[14] && !Chroma.SequenceEqual(picture[tables.Quantizer(frame[14])]))
                        {
                            throw new NotSupportedException("RTP/JPEG requires identical Cb and Cr quantization.");
                        }
                        Header = new(width, height, frame[7], 255, restart);
                        scanWithEndMarker = ReadScan(picture[position..]);
                        return;
                    case 0xee when segment.Length >= 12 && segment.StartsWith("Adobe"u8) && segment[11] != 1:
                        throw new NotSupportedException("RTP/JPEG requires YCbCr samples.");
                    case >= 0xe0 and <= 0xef or 0xfe:
                        break;
                    default:
                        throw new NotSupportedException($"JPEG marker FF{marker:X2} is not supported by RTP/JPEG.");
                }
            }
        }

        private static (int Width, int Height) ReadDimensions(ReadOnlySpan<byte> frame)
        {
            if (frame.Length < 6 || frame.Length != 6 + frame[5] * 3)
            {
                throw new InvalidDataException("Invalid JPEG frame header length.");
            }
            if (frame[0] != 8 || frame[5] != 3 || frame[7] is not (0x21 or 0x22) || frame[10] != 0x11 || frame[13] != 0x11)
            {
                throw new NotSupportedException("RTP/JPEG requires 8-bit 4:2:2 or 4:2:0 sampling.");
            }
            if (frame[6] == frame[9] || frame[6] == frame[12] || frame[9] == frame[12])
            {
                throw new InvalidDataException("Duplicate JPEG component identifier.");
            }
            int width = BinaryPrimitives.ReadUInt16BigEndian(frame[3..]);
            int height = BinaryPrimitives.ReadUInt16BigEndian(frame[1..]);
            if (width == 0 || height == 0)
            {
                throw new InvalidDataException("RTP/JPEG requires known nonzero dimensions.");
            }
            if (width > RtpJpegFrameHeader.MaximumDimension || height > RtpJpegFrameHeader.MaximumDimension)
            {
                throw new NotSupportedException("The picture dimensions exceed the RFC 2435 eight-bit block counts.");
            }
            return (width, height);
        }

        private static ReadOnlySpan<byte> ReadScan(ReadOnlySpan<byte> data)
        {
            ReadOnlySpan<byte> eoi = [0xff, 0xd9];
            int end = data.EndsWith(eoi) ? data.Length - eoi.Length : data.LastIndexOf(eoi);
            if (end <= 0)
            {
                throw new InvalidDataException("The JPEG picture needs a nonempty scan followed by EOI.");
            }
            if (end > RtpJpegFrameHeader.MaximumScanLength)
            {
                throw new NotSupportedException("The JPEG scan exceeds the RTP/JPEG 24-bit fragment extent.");
            }
            if (data[(end + 2)..].ContainsAnyExcept((byte)0, (byte)255))
            {
                throw new InvalidDataException("The RTP/JPEG input contains data after the picture.");
            }
            return data[..(end + 2)];
        }
    }
}
