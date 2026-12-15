// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Packetizes a borrowed sequential JPEG picture into RFC 2435 payloads without re-encoding.</summary>
    public ref struct RtpJpegPacketizer : IRtpVideoPacketizer
    {
        private readonly RtpJpegSource source;
        private readonly uint parameters;
        private int offset;

        /// <summary>Provide one complete 8-bit YCbCr 4:2:0 or 4:2:2 picture with standard Huffman coding.
        /// Keep the bytes unchanged until the last packet has been written.</summary>
        public RtpJpegPacketizer(ReadOnlySpan<byte> picture)
        {
            source = new(picture);
            parameters = source.Header.Parameters;
        }

        /// <summary>Exact picture width before rounding to eight-pixel units in the payload header.</summary>
        public readonly int Width => source.Header.Width;

        /// <summary>Exact picture height before rounding to eight-pixel units in the payload header.</summary>
        public readonly int Height => source.Header.Height;

        /// <summary>Writes one fragment without the RTP header. Use one 90 kHz timestamp per picture.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryWritePayload(scoped Span<byte> destination, out int written, out bool marker)
        {
            written = 0;
            marker = false;
            if (offset >= source.ScanLength)
            {
                return false;
            }
            int start = source.Header.Length;
            if (destination.Length <= start)
            {
                ThrowSmallBuffer();
            }
            if (offset == 0)
            {
                start += WriteTables(destination[start..]);
            }
            BinaryPrimitives.WriteUInt64BigEndian(destination, ((ulong)(uint)offset << 32) | parameters);
            if (source.Header.RestartInterval != 0)
            {
                // RFC 2435 section 3.1.7, fragments need not align with restart intervals.
                uint restart = ((uint)source.Header.RestartInterval << 16) | ushort.MaxValue;
                BinaryPrimitives.WriteUInt32BigEndian(destination[8..], restart);
            }
            int size = Math.Min(source.ScanLength - offset, destination.Length - start);
            source.CopyScan(offset, destination.Slice(start, size));
            offset += size;
            written = start + size;
            marker = offset == source.ScanLength;
            return true;
        }

        private readonly int WriteTables(Span<byte> tables)
        {
            int bytes = source.Luma.Length + source.Chroma.Length;
            if (tables.Length <= 4 + bytes)
            {
                ThrowSmallBuffer();
            }
            tables[0] = 0;
            tables[1] = (byte)((source.Luma.Length == 128 ? 1 : 0) | (source.Chroma.Length == 128 ? 2 : 0));
            BinaryPrimitives.WriteUInt16BigEndian(tables[2..], (ushort)bytes);
            source.Luma.CopyTo(tables[4..]);
            source.Chroma.CopyTo(tables[(4 + source.Luma.Length)..]);
            return 4 + bytes;
        }

        private static void ThrowSmallBuffer() =>
            throw new ArgumentException("The RTP payload cannot hold the JPEG headers and scan data.", "destination");
    }
}
