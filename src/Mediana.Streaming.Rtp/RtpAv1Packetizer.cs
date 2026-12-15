// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Packetizes one borrowed low-overhead AV1 temporal unit for AOMedia RTP transmission.</summary>
    public ref struct RtpAv1Packetizer : IRtpVideoPacketizer
    {
        private Av1ObuReader reader;
        private ReadOnlySpan<byte> body;
        private int header;
        private int layer;
        private bool continuation;
        private bool startsSequence;
        private bool available;

        /// <summary>Use an in-band sequence header for a new coded video sequence. The optional flag
        /// overrides detection from the sequence and first frame headers.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public RtpAv1Packetizer(ReadOnlySpan<byte> temporalUnit, bool? startsCodedVideoSequence = null)
        {
            if (temporalUnit.IsEmpty)
            {
                throw new ArgumentException("An AV1 temporal unit cannot be empty.", nameof(temporalUnit));
            }
            reader = new(temporalUnit, allowImplicitFinalSize: true);
            ReadNext();
            startsSequence = startsCodedVideoSequence ?? (available && header >> 3 is not (3 or 6) &&
                RtpAv1Sequence.StartsWithKeyFrame(header >> 3, body, reader));
        }

        /// <summary>Writes a payload without its RTP header. Use one 90 kHz timestamp for the whole temporal unit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryWritePayload(scoped Span<byte> destination, out int written, out bool marker)
        {
            written = 0;
            marker = false;
            if (!available)
            {
                return false;
            }
            if (destination.Length <= MinimumBytes)
            {
                throw new ArgumentException("The RTP payload cannot hold the AV1 aggregation and element headers.", nameof(destination));
            }

            int flags = (continuation ? 0x80 : 0) | (startsSequence ? 8 : 0);
            startsSequence = false;
            int packetLayer = -1;
            int count = 0;
            int position = 1;
            bool more;
            do
            {
                if (layer >= 0)
                {
                    packetLayer = layer;
                }
                position += WriteElement(destination[position..], ++count, packetLayer, out more);
            }
            while (more);

            if (count <= 3)
            {
                flags |= count << 4;
            }
            destination[0] = (byte)(flags | (continuation ? 0x40 : 0));
            marker = !available;
            written = position;
            return true;
        }

        private readonly int HeaderBytes => continuation ? 0 : layer < 0 ? 1 : 2;
        private readonly int MinimumBytes => Math.Max(1, HeaderBytes);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int WriteElement(scoped Span<byte> destination, int number, int packetLayer, out bool more)
        {
            int prefix = HeaderBytes;
            int elementHeader = header;
            int extension = layer;
            ReadOnlySpan<byte> data = body;
            int length = prefix + data.Length;
            int capacity = destination.Length;
            if (number > 3)
            {
                capacity = MaxSizedElement(capacity);
            }
            more = false;
            if (length > capacity)
            {
                length = capacity;
                data = body[..(length - prefix)];
                body = body[data.Length..];
                continuation = true;
            }
            else if (reader.IsComplete)
            {
                continuation = false;
                available = false;
            }
            else
            {
                ReadNext();
                // With four or more elements W is zero, so even the last length must fit.
                int spare = destination.Length - length - Av1ObuSize.Width(length);
                more = available && (packetLayer < 0 || layer < 0 || layer == packetLayer) &&
                    spare >= MinimumBytes + (number >= 3 ? 1 : 0);
            }
            int position = more || number > 3 ? Av1ObuSize.Write(destination, length) : 0;
            if (prefix != 0)
            {
                destination[position++] = (byte)elementHeader;
                if (prefix == 2)
                {
                    destination[position++] = (byte)extension;
                }
            }
            data.CopyTo(destination[position..]);
            return position + data.Length;
        }

        private static int MaxSizedElement(int capacity)
        {
            int size = capacity - Av1ObuSize.Width(capacity);
            if (Av1ObuSize.Width(size + 1) < capacity - size)
            {
                size++;
            }
            return size;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ReadNext()
        {
            continuation = false;
            available = false;
            int offset = reader.ByteOffset;
            while (reader.TryRead(out int type, out body))
            {
                if (type == 2 && offset != 0)
                {
                    throw new InvalidDataException("An AV1 RTP access unit contains another temporal delimiter.");
                }
                if (type is 2 or 8)
                {
                    offset = reader.ByteOffset;
                    continue;
                }
                header = type << 3;
                layer = -1;
                if (reader.HasExtension)
                {
                    header |= 4;
                    layer = (reader.TemporalId << 5) | (reader.SpatialId << 3);
                }
                available = true;
                return;
            }
        }
    }
}
