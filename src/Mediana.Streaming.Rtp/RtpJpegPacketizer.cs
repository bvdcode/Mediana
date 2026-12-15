// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Packetizes a borrowed sequential JPEG picture into RFC 2435 payloads without re-encoding.</summary>
    public ref struct RtpJpegPacketizer : IRtpVideoPacketizer
    {
        private readonly RtpJpegSource source;
        private int offset;

        /// <summary>Provide one complete 8-bit YCbCr 4:2:0 or 4:2:2 picture with standard Huffman coding.
        /// Keep the bytes unchanged until the last packet has been written.</summary>
        public RtpJpegPacketizer(ReadOnlySpan<byte> picture)
        {
            source = new(picture);
        }

        /// <summary>Exact picture width before rounding to eight-pixel units in the payload header.</summary>
        public readonly int Width => source.Header.Width;

        /// <summary>Exact picture height before rounding to eight-pixel units in the payload header.</summary>
        public readonly int Height => source.Header.Height;

        /// <summary>Writes one fragment without the RTP header. Use one 90 kHz timestamp per picture.</summary>
        public bool TryWritePayload(scoped Span<byte> destination, out int written, out bool marker)
        {
            written = 0;
            marker = false;
            if (offset == source.Scan.Length)
            {
                return false;
            }
            int header = source.Header.Length;
            int tableBytes = source.Luma.Length + source.Chroma.Length;
            int start = header + (offset == 0 ? 4 + tableBytes : 0);
            if (destination.Length <= start)
            {
                throw new ArgumentException("The RTP payload cannot hold the JPEG headers and scan data.", nameof(destination));
            }
            source.Header.Write(destination, offset);
            if (offset == 0)
            {
                Span<byte> tables = destination[header..];
                tables[0] = 0;
                tables[1] = (byte)((source.Luma.Length == 128 ? 1 : 0) | (source.Chroma.Length == 128 ? 2 : 0));
                BinaryPrimitives.WriteUInt16BigEndian(tables[2..], (ushort)tableBytes);
                source.Luma.CopyTo(tables[4..]);
                source.Chroma.CopyTo(tables[(4 + source.Luma.Length)..]);
            }
            int size = Math.Min(source.Scan.Length - offset, destination.Length - start);
            source.Scan.Slice(offset, size).CopyTo(destination[start..]);
            offset += size;
            written = start + size;
            marker = offset == source.Scan.Length;
            return true;
        }
    }
}
