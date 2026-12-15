// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Emits complete units, consecutive fragments or length-delimited aggregations in NAL order.</summary>
    internal struct RtpNalPacketizer<TSource>(TSource source, bool aggregate, bool fragment)
        where TSource : struct, IRtpNalSource<TSource>
    {
        private ReadOnlyMemory<byte> current;
        private int offset;
        private bool readFailed;

        public bool TryWritePayload(Span<byte> destination, out int written, out bool marker)
        {
            written = 0;
            marker = false;
            if (current.IsEmpty && !TryReadUnit())
            {
                return false;
            }
            if (offset != 0 || current.Length > destination.Length)
            {
                written = WriteFragment(destination);
            }
            else
            {
                written = WriteUnits(destination);
            }
            marker = source.IsComplete && current.IsEmpty;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryReadUnit()
        {
            if (readFailed)
            {
                throw new InvalidDataException("An invalid NAL unit interrupted the access unit.");
            }
            if (source.IsComplete)
            {
                return false;
            }
            readFailed = true;
            bool available = source.TryRead(out ReadOnlyMemory<byte> unit);
            readFailed = false;
            current = unit;
            return available;
        }

        private int WriteFragment(Span<byte> destination)
        {
            int headerBytes = TSource.HeaderBytes + 1;
            if (!fragment || destination.Length <= headerBytes)
            {
                throw new ArgumentException("The payload buffer is too small for the negotiated RTP packetization mode.", nameof(destination));
            }
            bool first = offset == 0;
            if (first)
            {
                offset = TSource.HeaderBytes;
            }
            int count = Math.Min(destination.Length - headerBytes, current.Length - offset);
            bool last = count == current.Length - offset;
            source.WriteFragmentHeader(destination, (byte)((first ? 128 : 0) | (last ? 64 : 0)));
            current.Span.Slice(offset, count).CopyTo(destination[headerBytes..]);
            offset += count;
            if (last)
            {
                current = default;
                offset = 0;
            }
            return headerBytes + count;
        }

        private int WriteUnits(Span<byte> destination)
        {
            ReadOnlySpan<byte> first = current.Span;
            current = default;
            int minimumUnit = sizeof(ushort) + TSource.HeaderBytes;
            if (aggregate && !source.IsComplete && first.Length <= ushort.MaxValue &&
                first.Length <= destination.Length - 2 * minimumUnit)
            {
                TSource group = source;
                int position = minimumUnit + first.Length;
                while (destination.Length - position >= minimumUnit && TryReadUnit())
                {
                    // Keep the first non-fitting unit for the next call, including its parsed header.
                    if (current.Length > ushort.MaxValue || current.Length > destination.Length - position - sizeof(ushort))
                    {
                        break;
                    }
                    group.IncludeInAggregation(in source);
                    WriteAggregationUnit(destination[position..], current.Span);
                    position += sizeof(ushort) + current.Length;
                    current = default;
                }
                if (position > minimumUnit + first.Length)
                {
                    group.WriteAggregationHeader(destination);
                    WriteAggregationUnit(destination[TSource.HeaderBytes..], first);
                    return position;
                }
            }
            first.CopyTo(destination);
            return first.Length;
        }

        private static void WriteAggregationUnit(Span<byte> destination, ReadOnlySpan<byte> unit)
        {
            BinaryPrimitives.WriteUInt16BigEndian(destination, (ushort)unit.Length);
            unit.CopyTo(destination[sizeof(ushort)..]);
        }
    }
}
