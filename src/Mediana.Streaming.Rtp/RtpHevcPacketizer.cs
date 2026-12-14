// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Packetizes one borrowed HEVC access unit for RFC 7798 single-stream transmission in decoding order.</summary>
    public struct RtpHevcPacketizer
    {
        private readonly bool aggregate;
        private HevcNalUnitReader reader;
        private ReadOnlyMemory<byte> current;
        private HevcNalHeader header;
        private int offset;

        /// <summary>Use zero for Annex B or the NAL length field width from the HEVC configuration record.
        /// The input must remain unchanged until the last payload has been written.</summary>
        public RtpHevcPacketizer(ReadOnlyMemory<byte> accessUnit, int lengthSize = 0, bool aggregate = true)
        {
            if (lengthSize is not (0 or 1 or 2 or 4))
            {
                throw new ArgumentOutOfRangeException(nameof(lengthSize));
            }
            if (accessUnit.IsEmpty)
            {
                throw new ArgumentException("An HEVC access unit cannot be empty.", nameof(accessUnit));
            }
            this.aggregate = aggregate;
            reader = new(accessUnit, lengthSize);
        }

        /// <summary>Writes one payload excluding the RTP header. Keep the same 90 kHz timestamp until marker is true.</summary>
        public bool TryWritePayload(Span<byte> destination, out int written, out bool marker)
        {
            written = 0;
            marker = false;
            if (current.IsEmpty && !TryRead(ref reader, out header, out current))
            {
                return false;
            }
            if (offset != 0 || current.Length > destination.Length)
            {
                written = WriteFragment(destination);
            }
            else
            {
                if (!aggregate || !TryWriteAggregation(destination, out written))
                {
                    current.Span.CopyTo(destination);
                    written = current.Length;
                }
                current = default;
            }
            marker = reader.IsComplete && current.IsEmpty;
            return true;
        }

        private static bool TryRead(ref HevcNalUnitReader reader, out HevcNalHeader header, out ReadOnlyMemory<byte> unit)
        {
            if (!reader.TryRead(out header, out unit))
            {
                return false;
            }
            if (header.Type >= 48 || (unit.Length == HevcNalHeader.Length && header.Type is not (36 or 37)))
            {
                throw new InvalidDataException("The HEVC NAL unit cannot be carried as a single RTP payload or fragment.");
            }
            return true;
        }

        private int WriteFragment(Span<byte> destination)
        {
            const int headerBytes = HevcNalHeader.Length + 1;
            if (destination.Length <= headerBytes)
            {
                throw new ArgumentException("The destination cannot hold an HEVC RTP fragment.", nameof(destination));
            }
            bool first = offset == 0;
            if (first)
            {
                offset = HevcNalHeader.Length;
            }
            int count = Math.Min(destination.Length - headerBytes, current.Length - offset);
            bool last = count == current.Length - offset;
            destination[0] = (byte)((49 << 1) | (current.Span[0] & 1));
            destination[1] = current.Span[1];
            destination[2] = (byte)(header.Type | (first ? 128 : 0) | (last ? 64 : 0));
            current.Span.Slice(offset, count).CopyTo(destination[headerBytes..]);
            offset += count;
            if (last)
            {
                current = default;
                offset = 0;
            }
            return headerBytes + count;
        }

        private bool TryWriteAggregation(Span<byte> destination, out int written)
        {
            written = 0;
            const int minimumUnit = sizeof(ushort) + HevcNalHeader.Length;
            if (current.Length > ushort.MaxValue || current.Length > destination.Length - 2 * minimumUnit)
            {
                return false;
            }

            int layer = header.Layer;
            int temporalId = header.TemporalId;
            int position = minimumUnit + current.Length;
            HevcNalUnitReader lookahead = reader;
            while (destination.Length - position >= minimumUnit &&
                TryRead(ref lookahead, out HevcNalHeader nextHeader, out ReadOnlyMemory<byte> next))
            {
                if (next.Length > ushort.MaxValue || next.Length > destination.Length - position - sizeof(ushort))
                {
                    break;
                }

                layer = Math.Min(layer, nextHeader.Layer);
                temporalId = Math.Min(temporalId, nextHeader.TemporalId);
                WriteAggregationUnit(destination[position..], next.Span);
                position += sizeof(ushort) + next.Length;
                written = position;
                reader = lookahead;
            }
            if (written == 0)
            {
                return false;
            }

            destination[0] = (byte)((48 << 1) | (layer >> 5));
            destination[1] = (byte)(((layer & 31) << 3) | (temporalId + 1));
            WriteAggregationUnit(destination[HevcNalHeader.Length..], current.Span);
            return true;
        }

        private static void WriteAggregationUnit(Span<byte> destination, ReadOnlySpan<byte> unit)
        {
            BinaryPrimitives.WriteUInt16BigEndian(destination, (ushort)unit.Length);
            unit.CopyTo(destination[sizeof(ushort)..]);
        }
    }
}
