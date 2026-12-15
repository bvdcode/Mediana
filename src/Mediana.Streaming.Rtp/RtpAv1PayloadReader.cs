// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal ref struct RtpAv1PayloadReader
    {
        private ReadOnlySpan<byte> remaining;
        private int elements;

        public bool Continuation { get; }
        public bool Unfinished { get; }
        public bool NewSequence { get; }

        public RtpAv1PayloadReader(ReadOnlySpan<byte> data, bool marker)
        {
            if (data.Length < 2)
            {
                throw new InvalidDataException("The AV1 RTP aggregation has no OBU elements.");
            }
            Continuation = (data[0] & 0x80) != 0;
            Unfinished = (data[0] & 0x40) != 0;
            NewSequence = (data[0] & 8) != 0;
            elements = (data[0] >> 4) & 3;
            if ((Continuation && NewSequence) || (marker && Unfinished))
            {
                throw new InvalidDataException("The AV1 RTP fragment flags contradict the packet boundary.");
            }
            remaining = data[1..];
        }

        public bool TryRead(out ReadOnlySpan<byte> element, out bool continues)
        {
            if (remaining.IsEmpty)
            {
                element = default;
                continues = false;
                return false;
            }

            // W=0 prefixes every element. W=1..3 omits only the last length.
            int length = remaining.Length;
            if (elements != 1 && !Av1ObuSize.TryReadLength(ref remaining, out length))
            {
                throw new InvalidDataException("Invalid AV1 RTP element length.");
            }
            if (length <= 0 || length > remaining.Length || (length == remaining.Length && elements > 1))
            {
                throw new InvalidDataException("The AV1 RTP element extent disagrees with the aggregation header.");
            }
            element = remaining[..length];
            remaining = remaining[length..];
            if (elements != 0)
            {
                elements--;
            }
            continues = remaining.IsEmpty && Unfinished;
            return true;
        }
    }
}
