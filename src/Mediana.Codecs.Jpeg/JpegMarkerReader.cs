// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Jpeg;

namespace Mediana.Codecs.Jpeg
{
    internal class JpegMarkerReader(ReadOnlyMemory<byte> encoded, int maximumMarkers, CancellationToken token)
    {
        private int markers;
        internal int MarkersRead => markers;
        internal int Position;
        internal ReadOnlyMemory<byte> Encoded { get; } = encoded;

        internal byte NextMarker()
        {
            CountMarker();
            return JpegMarkers.ReadMarker(Encoded.Span, ref Position, token);
        }

        internal ReadOnlySpan<byte> ReadSegment() => JpegMarkers.ReadSegment(Encoded.Span, ref Position);

        internal void SkipEntropy()
        {
            const int cancellationInterval = 64 * 1024;
            ReadOnlySpan<byte> bytes = Encoded.Span;
            while (Position < bytes.Length)
            {
                token.ThrowIfCancellationRequested();
                int window = Math.Min(cancellationInterval, bytes.Length - Position);
                int markerOffset = bytes.Slice(Position, window).IndexOf((byte)255);
                if (markerOffset < 0)
                {
                    Position += window;
                    continue;
                }
                int start = Position + markerOffset;
                Position = start + 1;
                while (Position < bytes.Length && bytes[Position] == 255)
                {
                    token.ThrowIfCancellationRequested();
                    Position++;
                }
                if (Position >= bytes.Length)
                {
                    break;
                }
                byte code = bytes[Position++];
                if (code == 0)
                {
                    if (Position - start != 2)
                    {
                        throw new InvalidDataException("JPEG entropy byte stuffing is invalid.");
                    }
                    continue;
                }
                if (code is >= 208 and <= 215)
                {
                    CountMarker();
                    continue;
                }
                Position = start;
                return;
            }
            throw new InvalidDataException("JPEG entropy data has no terminating marker.");
        }

        private void CountMarker()
        {
            token.ThrowIfCancellationRequested();
            if (++markers > maximumMarkers)
            {
                throw new InvalidDataException("JPEG exceeds MaximumMarkers.");
            }
        }
    }
}
