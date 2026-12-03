// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Codecs.Jbig2
{
    internal partial class DocumentDecoder
    {
        private const int GenericHeaderLength = 18;

        private void ReadSegmentData(BitReader input, Segment segment)
        {
            if (segment.Length is int knownLength)
            {
                segment.Data = input.Take(knownLength);
                return;
            }

            ReadOnlySpan<byte> data = input.RemainingBytes;
            if (data.Length < GenericHeaderLength) { throw new InvalidDataException("Truncated JBIG2 generic region header."); }
            int flags = data[GenericHeaderLength - 1];
            bool mmr = (flags & 1) != 0;
            if ((flags & 0xf0) != 0) { throw new NotSupportedException("Extended JBIG2 templates are unsupported."); }
            int start = GenericHeaderLength + (mmr ? 0 : 2 * GenericAdaptiveCount(flags));
            ReadOnlySpan<byte> marker = mmr ? [0, 0] : [0xff, 0xac];
            int end = EndMarker(data, start, marker);
            uint height = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
            uint rows = BinaryPrimitives.ReadUInt32BigEndian(data[(end + marker.Length)..]);
            if (rows > height) { throw new InvalidDataException("JBIG2 row count exceeds the declared region height."); }
            segment.ActualRows = _budget.Count(rows, _budget.Options.MaximumPixels);
            segment.Data = input.Take(end + (mmr ? 0 : marker.Length));
            input.Take((mmr ? marker.Length : 0) + sizeof(uint));
        }

        private int EndMarker(ReadOnlySpan<byte> data, int start, ReadOnlySpan<byte> marker)
        {
            const int blockSize = 16 * 1024;
            int end = data.Length - sizeof(uint) - marker.Length;
            for (int position = start; position <= end;)
            {
                _budget.Cancellation.ThrowIfCancellationRequested();
                int count = Math.Min(end - position + 1, blockSize);
                int found = data.Slice(position, count + marker.Length - 1).IndexOf(marker);
                if (found >= 0) { return position + found; }
                position += count;
            }
            throw new InvalidDataException("Unknown-length JBIG2 region is missing its end marker or row count.");
        }

        private static int GenericAdaptiveCount(int flags) => (flags & 6) == 0 ? 4 : 1;
    }
}
