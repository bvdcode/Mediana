// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.Jpeg
{
    internal class Avi1MjpegPicture : IDisposable
    {
        internal JpegDocument First { get; }
        internal JpegDocument? Second { get; }

        private Avi1MjpegPicture(JpegDocument first, JpegDocument? second)
        {
            First = first;
            Second = second;
        }

        internal static Avi1MjpegPicture Read(ReadOnlyMemory<byte> packet, Avi1JpegHeader header,
            JpegDecodeOptions options, MediaBufferAllocator? allocator, CancellationToken token)
        {
            if (packet.Length > options.MaximumEncodedBytes)
            {
                throw new InvalidDataException("AVI1 Motion JPEG exceeds MaximumEncodedBytes.");
            }
            if (header.FieldNumber == 2)
            {
                throw new InvalidDataException("An AVI1 Motion JPEG packet must start with a frame or the first field.");
            }

            int maximumFieldPixels = header.FieldNumber == 0 ? options.MaximumPixels : options.MaximumPixels / 2;
            JpegDocument first = OpenField(packet, header, options, token, maximumFieldPixels, options.MaximumMarkers);
            JpegDocument? second = null;
            bool transferred = false;
            try
            {
                first.Read(allocator, componentSamples: true, embedded: true);
                int next = header.GetNextOffset(packet.Span, first.BytesConsumed);
                if (header.FieldNumber == 0)
                {
                    if (next != packet.Length)
                    {
                        throw new InvalidDataException("AVI1 Motion JPEG contains extra data after a complete frame.");
                    }
                }
                else
                {
                    if (next == packet.Length)
                    {
                        throw new NotSupportedException("A single AVI1 Motion JPEG field requires an explicit field reconstruction policy.");
                    }
                    ReadOnlyMemory<byte> remaining = packet[next..];
                    Avi1JpegHeader secondHeader = Avi1JpegHeader.Read(remaining.Span) ??
                        throw new InvalidDataException("AVI1 Motion JPEG is missing its second field header.");
                    if (secondHeader.FieldNumber != 2)
                    {
                        throw new InvalidDataException("The AVI1 Motion JPEG fields are out of order.");
                    }
                    second = OpenField(remaining, secondHeader, options, token,
                        maximumFieldPixels, options.MaximumMarkers - first.MarkersRead);
                    second.Read(allocator, componentSamples: true, embedded: true);
                    if (secondHeader.GetNextOffset(remaining.Span, second.BytesConsumed) != remaining.Length)
                    {
                        throw new InvalidDataException("AVI1 Motion JPEG contains extra data after the second field.");
                    }
                    ValidatePair(first, second);
                }
                Avi1MjpegPicture picture = new(first, second);
                transferred = true;
                return picture;
            }
            finally
            {
                if (!transferred)
                {
                    try { first.Dispose(); }
                    finally { second?.Dispose(); }
                }
            }
        }

        private static JpegDocument OpenField(ReadOnlyMemory<byte> packet, Avi1JpegHeader header,
            JpegDecodeOptions options, CancellationToken token, int maximumPixels, int maximumMarkers)
        {
            return new(header.GetJpeg(packet), options, null, null, token,
                fixedMotionHuffmanTables: true, maximumPixels: maximumPixels, maximumMarkers: maximumMarkers);
        }

        private static void ValidatePair(JpegDocument first, JpegDocument second)
        {
            if (first.Width != second.Width || first.Height != second.Height ||
                first.Components.Count != second.Components.Count)
            {
                throw new InvalidDataException("The AVI1 Motion JPEG fields have different image geometry.");
            }
            for (int index = 0; index < first.Components.Count; index++)
            {
                JpegComponent left = first.Components[index];
                JpegComponent right = second.Components[index];
                if (left.Id != right.Id || left.Horizontal != right.Horizontal || left.Vertical != right.Vertical)
                {
                    throw new InvalidDataException("The AVI1 Motion JPEG fields have different component layouts.");
                }
            }
        }

        public void Dispose()
        {
            try { First.Dispose(); }
            finally { Second?.Dispose(); }
        }
    }
}
